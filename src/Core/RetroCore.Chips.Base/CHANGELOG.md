# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [Unreleased]

### Added
- `ChipBase.PeekByte` and `ChipBase.PeekPort`: the debug read, which changes nothing inside the chip. A chip writes its
  own with `override`; the one of the base class refuses, so that no chip is read for real because a tool looked.
  `MemoryBase.PeekByte` is abstract, so memories and display chips have one too.
- `ChipBase.OnAddressesChanged`: a chip whose address range can be set calls it after each change, and the bus asks again
  which addresses it answers (`IMovableDevice`).
- `G711`: u-law and A-law to 16 bits and back.
- `BandLimitedConverter` also makes more samples than come in: `AdvanceOutput` tells of the next one.
- `SoundMixer.Render` fades over 3 milliseconds where a chip's samples run out and where they come
  back. Before, the sound dropped to zero between two samples, which is heard as a click.
- `SoundMixer.SetRunSpeed`: at another speed than 100 % the mixer makes as many samples as the sound
  device takes, for every chip. The pitch moves with the speed. Before, there were gaps in the sound
  below 100 % and dropped samples above it.
- `DisplayChipBase.PictureDone`, raised by `HasFrame(true)`: every chip that calls it when a picture is
  finished now tells the host at that moment.
- `WaveformScope`: an oscilloscope model for one sound chip. It takes the chip's most recent
  samples, finds a rising zero crossing so a steady tone stands still between refreshes, and
  reduces the window to a fixed number of display points with peak, RMS and a silence flag.
  Any front end can draw it; the RetroCore desktop app shows one per chip in the Sound Mixer.
- `SoundMixer.PeekRecentSamples(chip, buffer)`: copies a chip's newest samples straight from its
  ring buffer without consuming them, so a scope sees live audio instead of the statistics
  thread's delayed copy.
- `BandLimitedConverter`: turns a chip's output into samples without tones the chip did not play. The mean
  over a sample's time (`AudioResampler`) leaves such tones 25 to 30 dB below a high note, this 80 dB.

## [0.1.0] - Unreleased

### Added
- Initial package skeleton.
- Minimal `ChipBase` abstract class with `Name`, `ChipType`, `IsEnabled`, `Reset`, virtual `Tick`.
