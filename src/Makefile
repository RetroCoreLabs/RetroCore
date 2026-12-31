# =====================================================================
#  RetroCore / Nuget — machine launcher Makefile
#  In the repository: src/Makefile
#
#  See machine-run.md (next to this file) for the full architectural
#  inventory of "how to start a machine".
#
#  Conventions:
#    - All runners target net9.0; we always shell out to `dotnet run`.
#    - All project paths are relative to this Makefile's directory.
#    - Extra args after the make target: pass via ARGS="..."
#        e.g.   make runner-applei ARGS="--cli"
#               make sdl2 ARGS="--dap=4711"
#
#  `make help` lists every target with a one-line description.
# =====================================================================

# ----- Tooling --------------------------------------------------------
DOTNET ?= dotnet
CONFIG ?= Release
ARGS   ?=

# ----- Runner project paths (relative to this Makefile) ---------------
SDL2_PROJ     := RetroCore.Cli/RetroCore.Cli.csproj
CONSOLE_PROJ  := Apps/ConsoleCliDemo/ConsoleCliDemo.csproj
RUNNER_PROJ   := Apps/MachineRunner/MachineRunner.csproj
GRAPHICS_PROJ := Apps/GraphicsMachineRunner/GraphicsMachineRunner.csproj
CPM80_PROJ    := Apps/Cpm80Runner/Cpm80Runner.csproj
DAPHOST_PROJ  := Apps/DapMachineHost/DapMachineHost.csproj
DAPSMOKE_PROJ := Apps/DapSmokeRunner/DapSmokeRunner.csproj

RUN = $(DOTNET) run -c $(CONFIG) --project

# ----- Machine catalogue ---------------------------------------------
# IDs as exposed by [Machine(Id="...")] on each MachineBase subclass.
#
# This list is the STATIC mirror of the runtime catalogue. The real source
# of truth is the [Machine] attribute on each class, discovered at runtime
# by MachineCatalogueScanner. We keep a static list here because deriving
# it dynamically would mean spinning up a full host on every `make` call.
#
# When a new [Machine] is added: append its Id below and add FOLDER_<id>
# in the mapping further down. (Same convention as MACHINES-STATUS.md.)
#
# Convention relied on by `graphics-<id>`: catalogue Id must equal the
# [Machine(FolderName=...)] value case-insensitively, because
# GraphicsMachineRunner's --machine selector matches FolderName / class
# name (not Id). All 15 entries today honour this convention.
MACHINES := applei appleiiplus atarist cpm80 cpmz80 dragon32 dragon64 \
            generic8080 macclassic macIIci sun2 sun3 sun4c sun4m tiki100

# id -> folder mapping (for --dll path lookup in graphics runner)
FOLDER_applei      := AppleI
FOLDER_appleiiplus := AppleII
FOLDER_atarist     := AtariST
FOLDER_cpm80       := CPM80
FOLDER_cpmz80      := CpmZ80
FOLDER_dragon32    := Dragon
FOLDER_dragon64    := Dragon
FOLDER_generic8080 := Generic8080
FOLDER_macclassic  := MacClassic
FOLDER_macIIci     := MacIIci
FOLDER_sun2        := Sun2
FOLDER_sun3        := Sun3
FOLDER_sun4c       := Sun4c
FOLDER_sun4m       := Sun4m
FOLDER_tiki100     := Tiki100

# Path pattern for a machine package's built DLL (used by GraphicsMachineRunner --dll).
# Every Machines.* package keeps its csproj under <folder>/src/, so the build
# output lives at <folder>/src/bin/<Config>/net9.0/<dll>.
machine_csproj = RetroCore.Machines.$(FOLDER_$(1))/src/RetroCore.Machines.$(FOLDER_$(1)).csproj
machine_dll    = RetroCore.Machines.$(FOLDER_$(1))/src/bin/$(CONFIG)/net9.0/RetroCore.Machines.$(FOLDER_$(1)).dll

.DEFAULT_GOAL := help

# =====================================================================
#  help
# =====================================================================
.PHONY: help
help:
	@echo ""
	@echo "RetroCore Nuget — machine launcher"
	@echo "----------------------------------"
	@echo "Usage:   make <target> [ARGS=\"...\"]"
	@echo ""
	@echo "Generic runner targets (no machine pre-selected):"
	@echo "  sdl2                 SDL2 + F12 CLI overlay (catalogue REPL)"
	@echo "  console              Pure text CLI REPL (no graphics)"
	@echo "  runner               Generic MachineRunner (interactive picker)"
	@echo "  dap-host             Headless DAP host + REPL"
	@echo "  dap-smoke            DAP smoke test (no real machine)"
	@echo ""
	@echo "Hard-coded runners (need their own positional args via ARGS=):"
	@echo "  cpm80                Cpm80Runner — ARGS=\"<dir> <COM-file>\" required"
	@echo "  graphics             GraphicsMachineRunner (needs --dll via ARGS=)"
	@echo ""
	@echo "Per-machine shortcuts (auto-selects the [Machine] id):"
	@echo "  sdl2-<id>            retrocore-cli --machine <id>"
	@echo "  runner-<id>          MachineRunner <id>"
	@echo "  dap-<id>             DapMachineHost --machine <id> --dap"
	@echo "  graphics-<id>        GraphicsMachineRunner --dll <package-dll>"
	@echo "  build-<id>           dotnet build the single machine package"
	@echo ""
	@echo "Available machine ids:"
	@for id in $(MACHINES); do echo "    $$id"; done
	@echo ""
	@echo "Examples:"
	@echo "  make sdl2-applei"
	@echo "  make runner-dragon32 ARGS=\"--cli\""
	@echo "  make dap-macIIci ARGS=\"--wait\""
	@echo "  make graphics-sun3"
	@echo "  make cpm80 ARGS=\"./cpm-disk ZORK1.COM\""
	@echo ""
	@echo "Utility targets:"
	@echo "  list-machines        Print the machine id list, one per line"
	@echo "  build                Build the whole Nuget solution"
	@echo "  clean                dotnet clean the whole Nuget solution"
	@echo "  install              Build RetroCore as one file and install it (Linux, macOS)"
	@echo "                       ARGS=\"--pin\" also puts it on the toolbar; see ../build.sh --help"
	@echo ""
	@echo "Default config: Release. Override with CONFIG=Debug for debug builds."
	@echo ""

# =====================================================================
#  Generic runners
# =====================================================================
.PHONY: sdl2 console runner graphics dap-host dap-smoke cpm80

sdl2:
	$(RUN) $(SDL2_PROJ) -- $(ARGS)

console:
	$(RUN) $(CONSOLE_PROJ) -- $(ARGS)

runner:
	$(RUN) $(RUNNER_PROJ) -- $(ARGS)

graphics:
	$(RUN) $(GRAPHICS_PROJ) -- $(ARGS)

dap-host:
	$(RUN) $(DAPHOST_PROJ) -- $(ARGS)

dap-smoke:
	$(RUN) $(DAPSMOKE_PROJ) -- $(ARGS)

cpm80:
	@if [ -z "$(ARGS)" ]; then \
		echo "ERROR: cpm80 needs ARGS=\"<directory> <COM-file>\""; \
		exit 1; \
	fi
	$(RUN) $(CPM80_PROJ) -- $(ARGS)

# =====================================================================
#  Per-machine shortcuts (pattern rules)
# =====================================================================
SDL2_TARGETS     := $(addprefix sdl2-,$(MACHINES))
RUNNER_TARGETS   := $(addprefix runner-,$(MACHINES))
DAP_TARGETS      := $(addprefix dap-,$(MACHINES))
GRAPHICS_TARGETS := $(addprefix graphics-,$(MACHINES))
BUILD_TARGETS    := $(addprefix build-,$(MACHINES))

.PHONY: $(SDL2_TARGETS) $(RUNNER_TARGETS) $(DAP_TARGETS) $(GRAPHICS_TARGETS) $(BUILD_TARGETS)

$(SDL2_TARGETS): sdl2-%:
	$(RUN) $(SDL2_PROJ) -- --machine $* $(ARGS)

$(RUNNER_TARGETS): runner-%:
	$(RUN) $(RUNNER_PROJ) -- $* $(ARGS)

$(DAP_TARGETS): dap-%:
	$(RUN) $(DAPHOST_PROJ) -- --machine $* --dap $(ARGS)

$(GRAPHICS_TARGETS): graphics-%:
	$(DOTNET) build -c $(CONFIG) $(call machine_csproj,$*)
	$(RUN) $(GRAPHICS_PROJ) -- --dll $(call machine_dll,$*) --machine $* $(ARGS)

$(BUILD_TARGETS): build-%:
	$(DOTNET) build -c $(CONFIG) $(call machine_csproj,$*)

# =====================================================================
#  Utilities
# =====================================================================
.PHONY: list-machines build clean install

list-machines:
	@for id in $(MACHINES); do echo "$$id"; done

build:
	$(DOTNET) build -c $(CONFIG)

clean:
	$(DOTNET) clean -c $(CONFIG)

install:
	../build.sh --install $(ARGS)
