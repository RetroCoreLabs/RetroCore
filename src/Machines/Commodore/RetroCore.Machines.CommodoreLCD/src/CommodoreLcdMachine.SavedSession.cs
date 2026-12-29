//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.CommodoreLCD
{
    /// <summary>
    /// The saved session of the Commodore LCD: when the battery RAM is written to its file, and how the
    /// image is made that the ROM accepts at the next start.
    /// </summary>
    /// <remarks>
    /// <para>All 128 KB of RAM is battery-backed and some of it changes all the time, so "a byte was
    /// written" says nothing about a change. The RAM is compared with what was saved last instead,
    /// without the bytes a machine nobody touches changes by itself (<see cref="SessionChanged"/>).</para>
    /// <para>Making the image takes a second machine about as long as one picture (measured 2026-12-28).
    /// It is therefore made a piece at a time, beside the running machine's own instructions.</para>
    /// </remarks>
    public sealed partial class CommodoreLcdMachine
    {
        // How often the RAM is compared with what was saved, in the machine's own time.
        private const long SessionCheckNanoseconds = 1_000_000_000;

        // The least time between two writes: a running program can change the RAM all the time.
        private const long SessionWriteNanoseconds = 5_000_000_000;

        // A resumed application is started anew and rewrites parts of the RAM. Measured 2026-12-28 for
        // all nine applications: nothing but the bytes below changes any more after 20 seconds.
        private const long ResumeSettleNanoseconds = 20_000_000_000;

        // The zero page and the stack ($0000-$01FF) change with every instruction; they are not compared.
        private const int FirstComparedByte = 0x0200;

        // The bytes above them that change with nobody at the keyboard, measured 2026-12-28 with each of
        // the nine applications left alone for 100 seconds: counters of the KERNAL and of the menu's
        // clock. All of them are below $0800.
        private const int FirstByteAfterCounters = 0x0800;
        private static readonly ushort[] SelfChangingBytes =
        {
            0x0385, 0x038F, 0x0390, 0x0391, 0x0396, 0x0397, 0x03C0, 0x03FD, 0x0405,
            0x0411, 0x0412, 0x0413, 0x0414,
            0x0576, 0x0577, 0x0578, 0x0579, 0x0587, 0x0589, 0x058A, 0x05BE, 0x05BF,
        };

        // Upper bound on instructions the clean-shutdown takes to stamp the marker and reach $8532.
        // Measured well under 2 M from a live app; the cap only guards against a stuck twin.
        private const int ShutdownStampBudget = 8_000_000;

        // The RAM as it was when the last image was made, or as the resumed session left it; null when
        // nothing is saved yet.
        private byte[]? _savedRam;

        // The RAM as it was when the image now being made was begun.
        private byte[]? _stampedRam;

        // The image being made on the second machine: whether there is one, the application it starts,
        // whether the relaunch stub is in it, and the instructions the ROM's routine may still take.
        private bool _stamping;
        private byte _stampApp;
        private bool _stubPlanted;
        private int _stampBudget;

        // When the RAM was compared and when it was written last, in the machine's own time.
        private long _sessionCheckedAt;
        private long _sessionWrittenAt = -SessionWriteNanoseconds;

        // A resumed session that nobody has touched yet, and until when it may still settle.
        private bool _settling;
        private long _settledAt;

        // Set while a launch runs its own bootstrap: the RAM is half made then.
        private bool _autoSaveSuspended;

        // Second machine that stamps the KERNAL validity marker (CaptureSuspendImage), kept so a save
        // never rebuilds the chips or reloads ROMs. Never Run() by the host.
        private CommodoreLcdMachine? _suspendTwin;

        /// <summary>
        /// When set, the running session is persisted like the real laptop's battery RAM: a periodic
        /// autosave (and <see cref="MachineBase.Stop"/>) writes a restorable suspend image, and
        /// <see cref="TryResumeSavedState"/> brings the saved app back on the next launch.
        /// </summary>
        /// <remarks>
        /// Off by default so unit tests never write to the machine home. A host turns it on (and calls
        /// <see cref="TryResumeSavedState"/> once at start-up) to get transparent save/restore.
        /// </remarks>
        public bool PersistStateAcrossSessions { get; set; }

        // Called every 1024 instructions: compares the RAM once a second, and makes and writes the image
        // of a changed one, as many instructions on the second machine as this one has just run.
        private void ServiceAutoSuspend(int instructions)
        {
            if (!PersistStateAcrossSessions) return;
            if (_autoSaveSuspended)
            {
                _settling = false;      // the user started an application
                return;
            }

            if (_stamping)
            {
                if (AdvanceSuspendImage(instructions))
                {
                    _stamping = false;
                    WriteSession(_suspendTwin!._mmu.GetNvramSnapshot());
                }
                return;
            }

            long now = DeviceScheduler!.CurrentTime.Nanoseconds;
            if (_settling && (_keyboard.NumKeysDown() > 0 || _keyboard.QueuedCount > 0 || now >= _settledAt))
            {
                // What changes from here on is the user's.
                _settling = false;
            }
            if (now < _sessionCheckedAt) _sessionCheckedAt = now;
            if (now - _sessionCheckedAt < SessionCheckNanoseconds) return;
            _sessionCheckedAt = now;

            if (_settling)
            {
                _mmu.Ram.CopyTo(_savedRam!, 0);
                return;
            }
            if (now < _sessionWrittenAt) _sessionWrittenAt = now;
            if (now - _sessionWrittenAt < SessionWriteNanoseconds || !SessionChanged()) return;
            BeginSuspendImage();
        }

        // The RAM now is what the file holds: the session was read from it.
        private void NoteResumed()
        {
            _savedRam ??= new byte[_mmu.Ram.Length];
            _mmu.Ram.CopyTo(_savedRam, 0);
            _settling = true;
            _settledAt = DeviceScheduler!.CurrentTime.Nanoseconds + ResumeSettleNanoseconds;
        }

        // Whether the RAM differs from what was saved in more than the machine's own counters and what is
        // on the screen: the clock ticks and the cursor blinks there, and a resumed application draws it
        // anew. False while there is no session to save (a cold start or a launch in progress).
        private bool SessionChanged()
        {
            byte[] ram = _mmu.Ram;
            if (_autoSaveSuspended || _settling || ram[CurrentAppSlot] == 0) return false;
            if (_savedRam == null) return true;

            int next = 0;
            for (int i = FirstComparedByte; i < FirstByteAfterCounters; i++)
            {
                if (next < SelfChangingBytes.Length && SelfChangingBytes[next] == i)
                {
                    next++;
                    continue;
                }
                if (ram[i] != _savedRam[i]) return true;
            }

            _lcd.GetScreenMemory(out int start, out int length);
            int from = Math.Clamp(start, FirstByteAfterCounters, ram.Length);
            int to = Math.Clamp(start + length, from, ram.Length);
            return !SameBytes(ram, FirstByteAfterCounters, from) || !SameBytes(ram, to, ram.Length);
        }

        // Whether a part of the RAM is what was saved.
        private bool SameBytes(byte[] ram, int from, int to)
        {
            return ram.AsSpan(from, to - from).SequenceEqual(_savedRam.AsSpan(from, to - from));
        }

        // Writes an image, and remembers the RAM it was made from when that succeeded. A folder that
        // cannot be written is tried again after the usual time between two writes.
        private int WriteSession(byte[] image)
        {
            _mmu.SetSnapshotOverride(image);
            int written = base.SaveNonVolatileMemory(force: true);
            _sessionWrittenAt = DeviceScheduler!.CurrentTime.Nanoseconds;
            if (written > 0)
            {
                (_savedRam, _stampedRam) = (_stampedRam, _savedRam);
                _settling = false;
            }
            return written;
        }

        /// <summary>
        /// Writes the battery RAM to its file as an image the ROM restores at the next start (see
        /// <see cref="CaptureSuspendImage"/>), when it changed since the last write.
        /// </summary>
        /// <param name="force">True to write it also when nothing changed.</param>
        /// <returns>The number of regions written (0 or 1).</returns>
        public override int SaveNonVolatileMemory(bool force = false)
        {
            if (!PersistStateAcrossSessions) return 0;          // tests / non-persistent hosts: never write
            if (!force && !SessionChanged()) return 0;
            return WriteSession(CaptureSuspendImage());
        }

        /// <summary>
        /// Produce a <b>restorable</b> suspend image of the current battery RAM without disturbing this
        /// running machine. A periodic autosave can call this at any instruction boundary and the live
        /// session keeps running untouched.
        /// </summary>
        /// <returns>
        /// A 128 KB RAM image carrying the KERNAL's own "previous state" validity marker, so a later boot
        /// restores it instead of landing in the "COULD NOT RESTORE PREVIOUS STATE" recovery screen.
        /// </returns>
        /// <remarks>
        /// A raw <see cref="SaveNvram"/> snapshot is <b>not</b> restorable: the reset routine
        /// (<c>KL_RESET</c>) refuses any image whose <c>$0207</c> saved-SP and <c>$DD/$DE/$DF</c> RAM
        /// checksum (computed by <c>L83A2</c> over <c>$0000-$0FFF</c>) do not agree. The real laptop
        /// writes that marker from its clean-shutdown routine (<c>L84FA</c>) when you switch OFF. Rather
        /// than re-implement the self-referential checksum in C#, this seeds a throwaway twin machine with
        /// our live RAM and runs the genuine <c>L84FA</c> on the twin — the ROM stamps its own marker —
        /// then snapshots the twin. This machine's RAM, CPU and chips are never touched (we only read our
        /// RAM into the twin), so the running session is unaffected.
        /// </remarks>
        public byte[] CaptureSuspendImage()
        {
            BeginSuspendImage();
            AdvanceSuspendImage(ShutdownStampBudget);
            _stamping = false;
            return _suspendTwin!._mmu.GetNvramSnapshot();
        }

        /// <summary>
        /// Copies the battery RAM as it is now into the second machine, which stands at the start of
        /// the ROM's shutdown routine afterwards (<see cref="AdvanceSuspendImage"/> runs it).
        /// </summary>
        private void BeginSuspendImage()
        {
            // The twin starts cold (its constructor Resets into KERN map, so $84FA ROM and low RAM are
            // both visible); seed it with our live battery RAM, including the current-app index at $0200.
            // Snapshot our LIVE CPU state. Copying it into the twin (whose page-1 stack arrives with the
            // RAM copy below) means the twin shares this session's exact call stack — essential for a
            // resumable image: the warm boot finishes with "plp; rts", so the stack at the saved SP must
            // return somewhere sensible. We make it return into a relaunch stub planted below.
            // Reuse one throwaway twin across saves so we don't rebuild the chip graph / reload ROMs every
            // autosave. Reset() restores its KERN map and fresh chip state; the RAM is then overwritten with
            // our live battery RAM. (The twin keeps PersistStateAcrossSessions off, so it never recurses.)
            CommodoreLcdMachine twin = _suspendTwin ??= new CommodoreLcdMachine();
            _mmu.Ram.CopyTo(_stampedRam ??= new byte[_mmu.Ram.Length], 0);
            twin.Reset();
            twin._mmu.LoadNvramSnapshot(_mmu.Ram);   // copies all 128 KB battery RAM, incl. the V1541 disk

            // The app the user is in right now. The clean-shutdown (its L8685 reinit) zeroes the current-app
            // slot ($0200) as part of resetting to a known-clean state, so we re-assert it just before the
            // checksum — otherwise the warm boot finds "no current app" and bails to the recovery screen.
            // A zero (e.g. captured at the bare monitor) falls back to the app picker.
            _stampApp = _mmu.Ram[CurrentAppSlot];
            if (_stampApp == 0) _stampApp = (byte)CommodoreLcdApp.Menu;

            // Fake a "jsr ShutdownEntry" whose return address is our relaunch stub (planted at $8527 below).
            // The shutdown saves this stack pointer to $0207; on the next power-on KL_RESET restores it,
            // re-establishes the I/O, then "plp; rts" drops into the stub — which re-launches the saved app
            // through the KERNAL's own menu launch routines exactly like BootToApp does, so the app comes
            // up clean (banner, READY, fresh screen editor) over the preserved battery RAM (V1541 intact).
            CpuState6502 st = twin._cpu.Registers.State;     // fresh post-Reset CPU state
            ushort resumeReturn = (ushort)(LaunchStubBase - 1);   // rts adds one → LaunchStubBase
            byte sp = st.SP;
            twin._mmu.Ram[StackPage + sp] = (byte)(resumeReturn >> 8);   // push return high
            sp--;
            twin._mmu.Ram[StackPage + sp] = (byte)(resumeReturn & 0xFF); // push return low
            sp--;
            st.SP = sp;
            st.PC = ShutdownEntry;
            st.stopMode = StopMode.NONE;
            twin._cpu.Registers.State = st;

            _stubPlanted = false;
            _stampBudget = ShutdownStampBudget;
            _stamping = true;
        }

        /// <summary>
        /// Runs the ROM's shutdown routine on the second machine for some instructions.
        /// </summary>
        /// <param name="instructions">How many instructions at most.</param>
        /// <returns>True when the image is stamped (or the routine used up its budget).</returns>
        private bool AdvanceSuspendImage(int instructions)
        {
            CommodoreLcdMachine twin = _suspendTwin!;
            for (int i = 0; i < instructions; i++)
            {
                ushort pc = twin._cpu.Registers.State.PC;
                if (pc == ShutdownSpin || _stampBudget-- <= 0) return true;   // marker fully stamped

                // Just before L83A2 runs: re-assert the current-app slot and plant the relaunch stub. Both
                // live in the checksummed region ($0000-$0FFF), so doing it here keeps the marker valid; and
                // the shutdown is past all its own RAM writes by now, so neither gets clobbered afterwards.
                if (pc == ShutdownChecksumPc && !_stubPlanted)
                {
                    twin._mmu.Ram[CurrentAppSlot] = _stampApp;
                    WriteLaunchStub(twin._mmu.Ram, _stampApp);
                    _stubPlanted = true;
                }

                twin._cpu.ExecuteOne();
                twin.DeviceScheduler?.ProcessTick();
            }
            return false;
        }
    }
}
