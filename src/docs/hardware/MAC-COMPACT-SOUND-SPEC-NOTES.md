# Macintosh 128K / 512K / Plus / SE sound output: hardware facts from Apple's documents

Research note behind `MacCompactSound` in `RetroCore.Machines.MacClassic` (2026-11-02).
Every fact is tagged with its source. "ROM" facts come from reading the ROM images with the
project's own 68000 disassembler; nothing comes from another emulator. Facts marked COMPUTED are
arithmetic on verified numbers; facts marked DERIVED are read off the Apple schematic and have not
been measured on a machine.

## 1. Sources

| Tag | Document |
|---|---|
| Guide | *Guide to the Macintosh Family Hardware*, 2nd edition, Apple / Addison-Wesley 1990 (vintageapple.org, inside_o) |
| IM II | *Inside Macintosh* Volume II, 1985, chapter 8 "The Sound Driver" and chapter 1 memory map (vintageapple.org) |
| IM III | *Inside Macintosh* Volume III, 1985, chapter 2 "The Macintosh Hardware" (vintageapple.org) |
| Schem | Apple Macintosh 128K/512K logic board schematic, RAM map and timing sheets, `EarlyMacSchematics.pdf` (bitsavers, apple/mac/schematic): page 2 logic board, page 5 timing, page 6 RAM map |
| ROM map | Apple MPW 3.5 ROM symbol maps `MacSEROM.lst`, `MacPlusROM.lst` |
| ROM | Our disassembly of the ROM images: 128K (28BA61CE), 512K (28BA4E50), Plus v3 (4D1F8172), SE (B2E362A8) |
| IM Sound | *Inside Macintosh: Sound* (1994), wave-table description; seen only through a search excerpt, page NOT VERIFIED |

The Mac SE developer notes and the Mac Plus/SE board schematics were NOT FOUND as readable documents.

## 2. Sound buffer: where, how big, what is in it

1. The main sound buffer starts at the top of RAM minus $300: $1FD00 in a 128K machine, $7FD00 in a 512K. IM III p. III-21 and p. III-44 (`soundLow .EQU $7FD00`, `pwmBuffer .EQU $7FD01` "main disk speed buffer"); Schem page 6 ("SOUND & SPEED BUFFER 1" at 01FD00 / 07FD00).
2. The alternate sound buffer is at the top of RAM minus $5F00, which is the main buffer minus $5C00. IM III p. III-21 ($1A100); Guide ch. 13 p. 429 ("SoundBase-$5C00"); Schem page 6 ("SOUND & SPEED BUFFER 2" at 01A100 / 07A100).
3. The memory layout from the top down: 28 bytes, 740-byte main sound buffer, 128 bytes for the System Error Handler, 21,888-byte main screen buffer, 796 bytes, 740-byte alternate sound buffer, 9,344 bytes, 21,888-byte alternate screen buffer. IM II p. II-19.
4. The global `SoundBase` holds the main buffer address; the constant is `soundLow`. IM III p. III-21, III-44; Guide ch. 13 p. 429 and p. 490.
5. Each buffer is 370 words (740 bytes). The high (even-address) byte of each word is the sound sample; the low (odd-address) byte is the disk-speed value. Guide ch. 13 p. 430; IM III p. III-21; IM II p. II-233 ("the Sound Driver uses the 370 even-numbered bytes"); Schem page 6 (EVEN BYTE / ODD BYTE).
6. Software must not write the low bytes: it would interfere with disk control for single-sided drives. Guide ch. 13 p. 430; IM III p. III-21.
7. Which buffer the hardware reads is chosen by VIA Data Register A bit 3 (`vSndPg2`): 0 = alternate buffer, 1 = main buffer. Guide ch. 4 Table 4-2 p. 160; Guide ch. 13 p. 430; IM III p. III-21/22.
8. The disk driver only writes disk-speed values into the MAIN buffer, so a program that selects the alternate buffer must switch back before a disk access. Guide ch. 13 p. 430; IM III p. III-22.
9. The ROM addresses the buffer through the RAM address wrap-around: the Plus and SE boot code uses $3FFD00 (the top of the 4 MB RAM block minus $300); the 128K/512K ROM uses $7FD00 plus the current RAM base. ROM: Plus v3 offset $290 `lea $3FFD00,a0`; SE offset $29F2; 128K offset $1F8 `lea $7FD00,a0` then `adda.l a3,a0` with a3 = $600000 (RAM at $600000 while the overlay is on). IM III p. III-17 and III-44 say addresses inside each 4 MB block wrap around. An emulator must mirror RAM through its block or the ROM beep writes land nowhere.

## 3. Sample format

10. A sample byte is "an instantaneous voltage to be sent to the speaker"; waveforms are normalised to positive numbers. IM II p. II-224.
11. The pulse width is "proportional to the value in the byte": a larger value is a wider pulse and a higher output voltage. Guide ch. 13 p. 430; IM III p. III-21 ("$00's for minimum volume, $FF's for maximum volume", p. III-22).
12. The rest level is $80. ROM: the Plus and SE beep routines end by filling all 370 high bytes with $80 (Plus offset $342, SE offset $2AA4) and leave sound enabled. IM Sound: bytes are offset values where $80 is amplitude 0 (NOT VERIFIED against the page). So: 8-bit unsigned, 0 = lowest voltage, 255 = highest, 128 = silence.
13. The square-wave synthesizer's amplitude parameter range is 0 to 255; the value written into the buffer can be read back from the global `SoundLevel`. IM II p. II-225, II-234.

## 4. Timing: one word per scan line

14. The hardware reads one word of the selected buffer during every horizontal blanking interval, including the "virtual" ones during vertical blanking, "just before each horizontal video line begins". Guide ch. 13 p. 430, ch. 2 p. 71; IM III p. III-18, III-21; Schem page 5 (/SND.SPEED load pulse at counts 0-1 of the 44-count line clock).
15. 370 words per frame at 60.147 Hz; "the exact sample rate is 22.2545 kHz". Guide ch. 13 p. 431; IM III p. III-21 (60.15 Hz).
16. Line timing: pixel clock 15.6672 MHz; 512 visible pixels = 32.68 µs; 192 pixel times of horizontal blanking = 12.25 µs; full line 44.93 µs; 342 visible lines plus 28 blanked = 370 lines = 16,625.8 µs. Guide ch. 12 p. 400-401. COMPUTED: 15,667,200 / 704 = 22,254.5 Hz; / 370 = 60.1473 Hz.
17. IM II p. II-227 uses the rounded 22,257 Hz; the exact value is the pixel clock divided by 704.
18. The highest tone the buffer can carry is 11,128 Hz. IM II p. II-233.
19. The Sound Driver refills its half of the buffer every vertical blanking interval; for square-wave sound it fills a constant value. IM II p. II-233; Guide ch. 13 p. 433.
20. The sound word is read in the one RAM cycle the logic reserves for it after each scan line. Guide ch. 12 p. 401-402; IM III p. III-18.

## 5. From sample byte to voltage: the PWM stage and the analogue stage

21. The general logic (the PWM PAL in the Plus and earlier machines, the BBU in the SE) takes the word, converts the high byte into one pulse per line whose width is proportional to the byte, and the "Sony sound chip" integrates the pulse train into a smoothly varying waveform, attenuates it by the 3-bit VIA volume value and drives the speaker / jack. Guide ch. 13 p. 430-431, ch. 2 p. 71; Figures 13-3 (Plus) p. 434 and 13-4 (SE) p. 435.
22. On the 128K/512K board the PWM counter is two 74LS161 4-bit counters cascaded, parallel-loaded from the latched high byte D8'-D15', load enable from the ASG PAL; the terminal-count output through an inverter is the SOUND line. The ASG PAL takes D0'-D5' (six bits of the low byte) and makes the SPEED line. Schem page 2. The LS161 clock and which edge ends the pulse were NOT READ from the scan: whether a byte of N gives N or 256-N counts is NOT VERIFIED; only "proportional to the value" is documented.
23. On the 128K/512K there is no single "Sony sound chip": SOUND line → C19 0.1 µF to ground → R14 47K → LF353 follower (bootstrap C18, bias R18 47K + R19 6.8K) → the summing node through R13 470K permanently and through three CD4016 analogue switches that add R12 470K, R17 150K and R16 68K → C11/C12 coupling → second LF353 → 2N4401/2N4403 push-pull (R29 150) → speaker, and via R7 47 Ω the earphone jack. Schem page 2, lower right.
24. Volume bits to switches: VIA PA0 → 4016 control pin 12 (R12 470K); PA1 → pin 6 (R17 150K); PA2 → pin 5 (R16 68K). Schem page 2. A fourth switch (control pin 13) shorts the R18/R19 bias junction to ground; its driving line was NOT traced (NOT VERIFIED; not a VIA pin).
25. Volume law. No Apple text gives dB steps or fractions: "eight levels", "111 = maximum, 000 = minimum, bit 2 = most significant" (Guide Figure 13-3 p. 434, Tables 4-2 and 4-3 p. 160-161). DERIVED from the schematic, treating the summing node as a current-summing point: conductance = 1/470K + PA0/470K + PA1/150K + PA2/68K, so the relative levels for volume 0..7 are about 0.08, 0.17, 0.34, 0.43, 0.65, 0.74, 0.92, 1.00: roughly linear in the value, and volume 0 is NOT silent. A paper derivation; the loading by the next stage changes the numbers. Measurement needed (BUGS.md).
26. Sound enable: VIA Data Register B bit 7 (`vSndEnb`): 0 = sound enabled, 1 = disabled. Guide ch. 4 Table 4-11 p. 168 (classic Macs), Table 4-12 p. 168 (SE); Guide ch. 13 p. 431; IM III p. III-21 (`BSET #vSndEnb,vBase+vBufB ;turn off sound`). On the schematic PB7 is the net SNDRES. Schem page 2.
27. Where the enable acts: the Guide's block diagrams draw PB7 as an on-off switch between the digital-to-analogue converter and the sound amplifier (Figures 13-3, 13-4). Whether SNDRES clears the LS161 counters or gates the analogue path was NOT READ with certainty. For an emulator: PB7 = 1 means no sound output; PB7 = 0 means the buffer samples are heard.
28. Timer-1 square-wave trick: with VIA ACR bits 7-6 set for square-wave output, timer 1 free-runs and inverts PB7 at every timeout, so a constant-filled buffer becomes a square wave of period 2 × 1.2766 µs × (T1 latch value). IM III p. III-22; Guide ch. 4 p. 180. The Sound Driver's square-wave frequency is 783,360 / count (IM II p. II-226). The emulator must implement the 6522's T1 PB7 toggle or the Sound Driver's beeps are silent.
29. Volume from software: a 3-bit number in the low bits of VIA Data Register A (`vSound` mask 7). Guide ch. 13 p. 431; IM III p. III-21. The user's setting lives in parameter RAM (Guide ch. 2 p. 74) and the global `SdVolume` ($260).
30. Output levels: the external jack gives 8 V peak-to-peak into 32 Ω or more; plugging into the jack disconnects the internal speaker. Guide ch. 13 p. 429 (IM III p. III-21: 600 Ω or more for the 128K/512K).

## 6. Plus and SE differences

31. Machines with the PWM system: 128K, 512K, 512Ke, Plus, SE. The SE/30, the II family and the Portable use the ASC with its own RAM and have no alternate buffer and no disk-speed signal. Guide ch. 13 p. 429, 436; ch. 2 p. 72.
32. The SE has ONLY ONE sound buffer (the main one). Guide ch. 13 p. 429, 433, Figure 13-4 p. 435. On the SE VIA Data Register A bit 3 is `vSync` (synchronous modem clock select), not `vSndPg2`. Guide Table 4-3 p. 161.
33. On the SE the BBU does what the PWM PAL does in the Plus: one word per line from the buffer, the sound PWM pulse every 44.93 µs to the Sony sound IC, and the disk-speed PWM for the external 400K drive. Guide ch. 2 p. 71; ch. 3 p. 111; ch. 13 p. 431.
34. SE volume is still VIA PA0-PA2 and enable is still PB7. Guide Tables 4-3 p. 161 and 4-12 p. 168, p. 163.
35. Sample rate and frame structure on the SE are the same. Guide ch. 13 p. 431; the SE ROM beep (fact 40) uses the same 370-word layout.
36. The Plus has two buffers and the PWM PAL. Guide Figure 13-3 p. 434.

## 7. The disk-speed byte (low byte of the same word)

37. The low byte of each word in the main buffer drives the motor-speed PWM for single-sided 400K drives: a pulse train "just as the sound PWM does for sound", averaged by the motor's inertia. Guide ch. 2 p. 72, ch. 13 p. 430; IM III p. III-33, III-44.
38. On the 128K/512K board the SPEED pulse is made by the ASG PAL from six bits D0'-D5' of the low byte. Schem page 2. 800K drives regulate their own speed and ignore the signal; the SE provides it only on the external connector; the SE FDHD, SE/30, Portable and the II family hold the line high. Guide ch. 2 p. 72; ch. 9.
39. Both bytes come from the one word fetched per line, so the sound model and the disk-speed model share one fetch from the buffer that `vSndPg2` selects.

## 8. What the ROM does at boot: the start-up beep

The beep is not a square wave from timer 1; it is sample data the ROM writes into the main sound buffer and reshapes every frame. All three ROM families use the same algorithm.

40. SE ROM (B2E362A8): `BOOTBEEP` at ROM offset $29EA (ROM map; `SYSTEMBEEP` $29B4 is the `_SysBeep` trap body and calls it too). Called from `STARTINIT1` at offset $6A with D0 = $28 (40), after `STARTTEST1`, `INITVIA`, `INITIWM`, `INITSCSI` and `WHICHCPU`, before the system heap is set up. ROM.
41. Plus ROM (4D1F8172): the same routine at offset $28A (entered by `lea return,a6; bra`, no stack yet, from offset $F4 with D3 = $28). Before it the ROM writes VIA ORA = $68 | (3-bit volume from D2, origin not traced), DDRA = $7F, IER = $82, PCR = 0. After it the ROM sets PB7 = 1 (offset $F8) and starts the RAM test. ROM.
42. 128K/512K ROM (28BA61CE / 28BA4E50, identical here): routine at offset $1EE, entered from offset $A8 with D3 = $28 after the ROM writes VIA ORA = $7B (overlay on, main buffers, volume 3), DDRA = $7F, ORB = $07 (PB7 = 0, sound on), DDRB = $87, IER = $82, PCR = 0. ROM.
43. What the routine does (Plus/SE version): a5 = VIA base $EFE1FE, a0 = a4 = $3FFD00. Wait one frame (if interrupts are enabled, wait for `Ticks` to change; else poll VIA IFR bit 1, CA1 = vertical blanking, with a timeout, and clear it). Delay loop of $D00 iterations. Fill 380 words with the high bytes 19 × $40, 19 × $FA, 19 × $06, 19 × $C0, repeated five times (the 128K ROM's order is $06, $C0, $40, $FA). `bclr #7,(a5)`: PB7 = 0, sound on (the 128K ROM does this first). Then for 41 frames: rewrite word i for i = 0..73 as (s[i+73] + 2·s[i+74] + s[i+75] + 3) shifted right 2 (a three-tap smoothing read 73 words ahead), then copy word i-37 into word i for i = 74..369, then wait for the next vertical blanking as above. Plus/SE: fill all 370 high bytes with $80 and return (PB7 left at 0; the Plus caller then sets PB7 = 1). 128K/512K: `bset #7,(a5)` (PB7 = 1) and return. ROM. COMPUTED: after the first frame the waveform repeats every 37 samples, which at 22,254.5 Hz is 601.5 Hz; the whole beep lasts about 42 frames, about 0.70 s.
44. The number 40 ($28) is the duration in frames; an outside write-up of the 512K/Plus ROM-inator kit gives the same byte as the start-up sound duration, 0.66 s (bigmessowires.com, "Changing the Macintosh start-up sound", 2015; secondary source).

## 9. Numbers an implementer needs, in one place

| Item | Value | Fact |
|---|---|---|
| Main buffer | top of RAM - $300, 370 words | 1, 5 |
| Alternate buffer | top of RAM - $5F00 (= main - $5C00); not on the SE | 2, 32 |
| Buffer select | VIA ORA bit 3, 1 = main, 0 = alternate | 7 |
| Volume | VIA ORA bits 2-0, 7 = loudest, 0 = quietest but not silent (derived) | 25, 29 |
| Enable | VIA ORB bit 7, 0 = sound on, 1 = off; T1 can toggle it | 26, 28 |
| Sample | high (even) byte, unsigned, $80 = rest | 5, 10-12 |
| Disk speed | low (odd) byte, six bits used, 400K drives only | 37, 38 |
| Fetch | one word per scan line, at the start of horizontal blanking | 14 |
| Line | 704 pixel clocks of 15.6672 MHz = 44.93 µs | 16 |
| Frame | 370 lines = 16,625.8 µs = 60.147 Hz | 15, 16 |
| Sample rate | 15,667,200 / 704 = 22,254.5 Hz | 16, 17 |
| Boot beep | 40 frames of ROM-written samples, PB7 = 0 during, see section 8 | 40-44 |

## 10. What the emulation does with this (MacCompactSound, 2026-11-02)

- One fetch per scan line on every model, from the buffer PA3 selects (always the main one on the SE); high byte to the sound output, low byte to the 400K speed control on the 128K/512K.
- The pulse is taken as integrated over its line: the line's level is the sample's fraction of full scale, centred on $80. The LS161 pulse shape itself (fact 22) is not modelled.
- Volume gains are the derived network of fact 25, computed from the four resistor values in code.
- PB7 is sampled per line from the VIA's pin (`MOS6522VIA.PortBPin7`), so timer 1's square wave reaches the sound.
- The line levels go through the shared `AudioResampler` to the host rate; the pitch is set by the machine's scan-line clock. Verified by `MacClassicSoundTests`: a 16-line square wave comes out at 1,391 Hz and the real 512K ROM's beep at 604 Hz against the 601.5 Hz the ROM's 37-word period gives.

## 11. Not found / not verified

- The Sony sound IC's part number and its internal filter/attenuator. NOT FOUND.
- The Plus and SE board schematics. NOT FOUND in readable form.
- The LS161 clock and pulse polarity (fact 22), the source of 4016 control pin 13 (fact 24), where PB7 mutes (fact 27). NOT VERIFIED.
- The volume-to-attenuation table: DERIVED only (fact 25); a measurement on a real machine or a SPICE run of the schematic is needed.
- Where the Plus ROM gets the 3-bit volume it writes into ORA before the beep (fact 41): not traced.
