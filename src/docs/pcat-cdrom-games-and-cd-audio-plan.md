# PC/AT: CD-ROM games and CD audio - plan

Next: CD music, the last and lowest item (steps 1 and 2 below).

Goal: a DOS game installs from a CD to the hard disk, runs, and its CD music is heard -
measured as non-silent audio samples at the machine's sound mixer.

## 1. Where the drive is now (2026-11-18)

Discs of several tracks and the data commands are in the ATA package
(`src/Buses/RetroCore.Buses.ATA`, see its README): `.iso` and `.cue` (one or several
BIN files; MODE1/2048, MODE1/2352, MODE2/2352, AUDIO; INDEX 00/01, PREGAP, POSTGAP, FLAGS) open
through the shared `CdRomImage`. READ TOC 0/1/2 lists audio tracks, READ (10)/(12) refuse audio
and pre-gaps the way SFF-8020i says, READ CD / READ CD MSF follow Table 99 (raw sectors and
CD-DA), READ HEADER and READ SUB-CHANNEL position work, SET CD SPEED is accepted. The PC/AT
`cdrom` slot takes `.iso` and `.cue`, by path (a `.cue` from a stream is refused).

Proved: FreeDOS 1.3 starts its installer from the data track of a CUE/BIN disc that also has an
audio track (`PcAtOtherOsBootTests.FreeDos13_LegacyCdAsCueBin_...`, [Explicit]); a real
mixed-mode disc (Quake 1.06, 11 tracks, PREGAP and INDEX 00) gives the track list its CUE sheet
says (`PcAtCdRomDriveTests.Quake106_...`, [Explicit], needs the disc in the PC/AT media folder's
`CD` folder).

Done 2026-11-21: Quake 1.06 installs from its CUE/BIN disc onto a second 127.5 MB disk and its demos run
(`PcAtQuakeTests.Quake106_FromItsCueBinDisc_InstallsOnABiggerDisk_AndRunsItsDemos`, [Explicit],
`Machines.PCAT/docs/quake-1.06.md`). The Media tab and retrocore-cli mount a `.cue`, and a `.bin` on its
own is refused with a message naming the `.cue` beside it (tests in the ATA, PC/AT, desktop app and CLI
test projects).

Still refused on purpose until the audio steps: PLAY AUDIO (45h, A5h, 47h), PAUSE/RESUME (4Bh),
PLAY CD (BCh) and SCAN (BAh). READ SUB-CHANNEL reports audio status 00h ("not supported"),
which is what SFF-8020i Table 116 gives for a drive without play commands.

## 2. Outstanding work, in order

1. **`FILE ... WAVE`** in the CUE reader (44.1 kHz 16-bit stereo PCM only). Then OGG, FLAC, CHD
   later.
2. **CD audio - last, very low priority (Ronny, 2026-11-18).**
   - Play commands: PLAY AUDIO(10) 45h, PLAY AUDIO(12) A5h, PLAY AUDIO MSF 47h, PAUSE/RESUME
     4Bh, STOP PLAY/SCAN 4Eh also stops audio, STOP via START/STOP UNIT. Playing a data track:
     CHECK CONDITION. These replace the tests that pin "audio refused" in
     `AtapiCdRomDeviceTests.cs`, on purpose - not deleted silently.
   - READ SUB-CHANNEL audio status 11h playing, 12h paused, 13h completed, 14h stopped by error,
     15h none; position follows the play position.
   - Mode page 0Eh channel select and volume applied to the samples; page 2Ah reports audio play.
   - `CdAudioPlayer` in the ATA package (`ISoundChip`), one sector every 1/75 s of EMULATED time,
     resampled to the mixer rate the way `SoundBlaster20Dac` does it. Never the host clock. The
     machine supplies only the hookup.
   - Sound card CD input: straight to the mixer now; an SB Pro/SB16 mixer with a CD volume input
     is a separate later job.
   - Tests: `PlayAudioMsf_SubChannelReportsPlaying`, `Pause_ThenResume_PositionHeld`,
     `Play_ReachesEnd_StatusCompleted`, `PlayAudio_OnDataTrack_CheckCondition`,
     `Stop_StatusNone`, `SubChannel_PositionAdvances75FramesPerEmulatedSecond`,
     `ModeSelect0E_VolumeZero_SilentSamples`, `CdAudio_PlayToneTrack_MixerGetsNonSilentSamples`,
     `CdAudio_OneEmulatedSecond_Consumes75Sectors`, `CdAudio_Paused_MixerGetsSilence`, then
     `FreeDos_CdPlayer_PlaysTrack2_MixerNonSilent` ([Explicit]; I have NOT verified whether UDVD2
     forwards play requests - if not, try another free driver, e.g. XCDROM/GCDROM, unverified).

Done when: the mixer receives non-silent CD audio from a game CD.

## Decisions (Ronny, 2026-11-18)

1. Formats: CUE+BIN and CUE+WAV first; OGG, FLAC and CHD later. **CD audio (music) as a whole is very low priority: it goes at the END of the queue, after everything else.** CD data (install and run games from CD) is the part that matters now.
2. Test game: keep searching for a legal free DOS game CD with music tracks.
3. SET CD SPEED is accepted; SCAN stays refused.
4. CD music goes straight to the machine mixer; a Sound Blaster Pro/16 mixer with a CD input is a separate later job.

## Free test game search (2026-11-18, short web search, not exhaustive)

No DOS CD game was found that is legal to download AND comes as a CD image with its audio tracks.
- Closest: Drascula (freeware since 2008, ScummVM games page). Its music ships only as a separate
  MP3/FLAC/OGG pack (reported one track short), so a CUE would have to be rebuilt; not verified to
  include the original DOS program.
- Command & Conquer (DOS, freeware since 2007) is a free CD for the DATA part (install and run from
  CD), plain ISO, 343 MB; its music is not CD audio (not verified).
- Not yet checked: Bethesda's free Arena and Daggerfall, Death Rally, 1990s shareware CDs,
  archive.org entries with a stated licence.
Until one is found, the automated tests use the test CD built inside the tests.

## Music-CD test disc and the CloneCD format (2026-11-18)

Ronny has a real audio CD image for the music step: Tempest 2000 - The Soundtrack (1994), kept
in his own folders, never in git. It is a CloneCD set (.img + .ccd + .sub), not a CUE sheet:
the .img is raw 2352-byte sectors (286,945, matching the lead-out exactly), the .ccd lists one
session with 12 AUDIO tracks (control 0, no pre-emphasis), about 63 minutes; the .sub holds the
96-byte subchannel data per sector. Open item for the music step: read CloneCD sets (.ccd for the
track list, .sub for the subchannel Q data) through the same shared CdRomImage opener, so a
music CD can be mounted as it was ripped. A hand-written .cue over the .img is the stopgap test
until then.
