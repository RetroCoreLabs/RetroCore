# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [Unreleased]

### Added
- `WaveformScope`: an oscilloscope model for one sound chip. It takes the chip's most recent
  samples, finds a rising zero crossing so a steady tone stands still between refreshes, and
  reduces the window to a fixed number of display points with peak, RMS and a silence flag.
  Any front end can draw it; the RetroCore desktop app shows one per chip in the Sound Mixer.
- `SoundMixer.PeekRecentSamples(chip, buffer)`: copies a chip's newest samples straight from its
  ring buffer without consuming them, so a scope sees live audio instead of the statistics
  thread's delayed copy.

## [0.1.0] - Unreleased

### Added
- Initial package skeleton.
- Minimal `ChipBase` abstract class with `Name`, `ChipType`, `IsEnabled`, `Reset`, virtual `Tick`.
