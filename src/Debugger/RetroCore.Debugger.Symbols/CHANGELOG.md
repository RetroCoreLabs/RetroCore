# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added
- Initial package skeleton (Phase D Wave D1).
- `SymbolsAssemblyMarker` — empty public type for assembly resolution.
- A source file is also found by the end of its path, so an editor's full path finds the file that the
  compiler wrote down with a shorter one.
- `ProgramSymbolBuilder` gathers the names and source lines of one program, and reads the source maps that the
  Norsk Data linkers `nd100-ld` and `ndlink` write.

### Fixed
- The source line of an address is the line of that instruction. Before, it was the line on which the
  function begins.
