# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs — https://github.com/RetroCoreLabs
#
# retrocore-cli as a container: one machine per container, no window, the machine's console on
# TCP (telnet), RetroCore's data folder (Machines, ROMs, disks, settings) mounted at /data.
# How to use it: src/docs/RETROCORE-CLI-DOCKER.md.
#
# The image takes the one-file Linux build of retrocore-cli; build it first, from src/Apps/RetroCore.Cli:
#   dotnet publish -c Release -r linux-x64 -o docker/out
# (the project file makes a publish for a system one file)
# then, from src/Apps/RetroCore.Cli/docker:
#   docker build -t retrocore-cli .
#
# Checked 2026-12-22 on Docker Desktop 29.10 (Windows): the image builds, the base image has setpriv,
# and a Sun-3 booted SunOS to its login prompt over telnet, from a Docker volume and from a Windows
# folder; run as PUID/PGID 1000 it started as user 1000 (seen to the PROM banner).

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0

COPY out/retrocore-cli /app/retrocore-cli
COPY retrocore-start.sh /app/retrocore-start.sh
RUN chmod 755 /app/retrocore-cli /app/retrocore-start.sh

# /data: the RetroCore data folder, mounted from outside (docker run -v <folder>:/data).
VOLUME /data

# The primary console (telnet); a second console port when SERIAL_PORT is used.
EXPOSE 2323

ENTRYPOINT ["/app/retrocore-start.sh"]
