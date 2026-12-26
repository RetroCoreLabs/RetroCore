# Changelog

## [Unreleased]

### Added
- Initial port of RetroCore debugger `.ini` DSL as `ScriptHost`.
- Directives: `LABEL:` / `GOTO` / `GOSUB` / `RETURN` / `VAR` / `UNSET` /
  `IF` / `INCLUDE` / `MENUSTART` / `MENUCHOICE` / `MENUVAR` / `MENUEND` /
  `SHOWMENU` / `@echo` / `#` / `EOF`.
- `VariableExpander` for case-insensitive `%VAR%` substitution.
- GOSUB stack with depth cap 16.
- INCLUDE depth cap 10 and circular-include detection.
