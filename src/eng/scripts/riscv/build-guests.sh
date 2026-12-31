#!/usr/bin/env bash
# Builds the RISC-V guest binaries the RetroCore tests load, from pinned sources.
# Run from Windows through build-guests.ps1, which finds the media root.
# Plan: src/docs/architecture/riscv-cpu-and-machines-plan.md
set -euo pipefail

# Pinned sources. riscv-tests has no release tags, so it is pinned by commit.
RISCV_TESTS_URL="https://github.com/riscv-software-src/riscv-tests"
RISCV_TESTS_COMMIT="3df703cd52d5f0d8224e3c50bf03c6cb70efff98"
FREERTOS_URL="https://github.com/FreeRTOS/FreeRTOS"
FREERTOS_TAG="202411.00"
XV6_URL="https://github.com/mit-pdos/xv6-riscv"
XV6_COMMIT="e93dabeb98431235c6e1a101cb96c73c923fdbc4"
OPENSBI_URL="https://github.com/riscv-software-src/opensbi"
OPENSBI_TAG="v1.7"
# NuttX and its applications are released together; the two tags must match.
NUTTX_URL="https://github.com/apache/nuttx"
NUTTX_APPS_URL="https://github.com/apache/nuttx-apps"
NUTTX_TAG="nuttx-13.1.0"
BUILDROOT_URL="https://gitlab.com/buildroot.org/buildroot.git"
BUILDROOT_TAG="2026.02.3"
# Berkeley SoftFloat and TestFloat (the ucb-bar repositories, Release 3e plus later fixes) have
# no tags, so they are pinned by commit.
SOFTFLOAT_URL="https://github.com/ucb-bar/berkeley-softfloat-3"
SOFTFLOAT_COMMIT="0a5ad290c6b287f6605bb99a35ad0842c1e61aa5"
TESTFLOAT_URL="https://github.com/ucb-bar/berkeley-testfloat-3"
TESTFLOAT_COMMIT="a9c849f1b0eb0264b626d9686ffae167d996e3be"
# riscv-arch-test (the ACT4 framework, branch act4) has no release tags, so it is pinned by
# commit. It needs the Sail reference model at the version its README names, GCC 15 or later,
# and mise (https://mise.jdx.dev), which installs its Python, Ruby and UDB tools.
ARCHTEST_URL="https://github.com/riscv/riscv-arch-test"
ARCHTEST_COMMIT="1dc6e770546f00b47d9a95ea0c397d7c24a50c1d"
SAIL_URL="https://github.com/riscv/sail-riscv/releases/download/0.16/sail-riscv-Linux-x86_64.tar.gz"
SAIL_VERSION="0.16"
ARCHTEST_GCC_URL="https://github.com/riscv-collab/riscv-gnu-toolchain/releases/download/2026.08.27/riscv64-elf-ubuntu-22.04-gcc.tar.xz"
ARCHTEST_GCC_RELEASE="2026.08.27"
# Debian's own riscv64 cloud image ("nocloud", no cloud-init seed needed to boot), pinned by
# its dated build folder and checked against the folder's SHA512SUMS.
DEBIAN_URL="https://cloud.debian.org/images/cloud/trixie/20261026-2643"
DEBIAN_IMAGE="debian-13-nocloud-riscv64-20261026-2643.qcow2"
DEBIAN_KERNEL_VERSION="6.12.113+deb13-riscv64"
# The desktop image installs XFCE into a copy of that disk from snapshot.debian.org at this
# moment, so every build gets the same package versions (the cloud image is from 2026-10-26).
DEBIAN_SNAPSHOT="20261027T000000Z"
DEBIAN_DESKTOP_DISK="4G"
# librsvg2-common is the SVG loader for gdk-pixbuf: without it xfdesktop cannot draw its built-in
# background (/usr/share/backgrounds/xfce/xfce-x.svg) and the desktop is black behind the icons.
DEBIAN_DESKTOP_PACKAGES="xfce4 xfce4-terminal lightdm lightdm-gtk-greeter xserver-xorg-core xserver-xorg-input-libinput dbus-x11 xfonts-base fonts-dejavu-core adwaita-icon-theme librsvg2-common"
DEBIAN_ROOT_PARTUUID="3dfd6945-38b4-4853-94da-744a2f793378"

# Bare-metal compiler and C library (Ubuntu: gcc-riscv64-unknown-elf, picolibc-riscv64-unknown-elf).
ELF_GCC="riscv64-unknown-elf-gcc"

# The committed test programs live beside the machine's tests, not in the media root.
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
ASSETS="${SCRIPT_DIR}/../../RetroCore.Machines.RiscV/tests/assets"

OUT=""
WORK="${HOME}/.cache/retrocore-riscv"
ARCHTEST_WORK=""
TOOLCHAIN="/opt/riscv/bin"
ONLY="all"

usage() {
    cat <<EOF
Usage: build-guests.sh --out DIR [--work DIR] [--toolchain DIR] [--only NAME]

  --out DIR        Media root for the RiscV machine (receives riscv-tests/...).
                   Windows paths are accepted and converted with wslpath.
  --work DIR       Clone and build folder (default: ${WORK}).
  --toolchain DIR  Folder holding riscv32-/riscv64-unknown-linux-gnu-gcc
                   (default: ${TOOLCHAIN}).
  --only NAME      Build one guest set: riscv-tests, hello, freertos, xv6, nuttx, opensbi,
                   linux, testfloat, debian, debian-desktop (default: all but the
                   two debian sets). linux builds a whole Buildroot
                   toolchain and kernel, about an hour the first time. testfloat
                   builds Berkeley SoftFloat and TestFloat and writes the vectors
                   for the Common.SoftFloat tests into softfloat/ (about 1 GB).
                   debian downloads Debian's riscv64 cloud image and writes its
                   kernel, initrd and raw 3 GiB disk into debian/ (built only when
                   asked for). debian-desktop installs XFCE into a 4 GiB copy of that
                   disk under QEMU and writes it into debian-desktop/ (build debian
                   first; an hour or more). archtest builds the riscv-arch-test ELFs
                   for the config in arch-test/retrocore-rv64gc and writes them into
                   riscv-arch-test/retrocore-rv64gc/ (built only when asked for;
                   needs mise, and about 8 GB in its work folder).
                   hello is written into the machine's tests/assets folder, the
                   others into the media root.
  --archtest-work DIR
                   Work folder for archtest: the toolchain, Sail, the checkout and
                   the generated tests (default: WORK/riscv-arch-test). A folder
                   under /mnt/... keeps the 8 GB off the WSL disk.
  --help           Show this text.
EOF
}

while [ $# -gt 0 ]; do
    case "$1" in
        --out) OUT="$2"; shift 2 ;;
        --work) WORK="$2"; shift 2 ;;
        --archtest-work) ARCHTEST_WORK="$2"; shift 2 ;;
        --toolchain) TOOLCHAIN="$2"; shift 2 ;;
        --only) ONLY="$2"; shift 2 ;;
        --help|-h) usage; exit 0 ;;
        *) echo "unknown option: $1" >&2; usage >&2; exit 2 ;;
    esac
done

if [ -z "$OUT" ]; then
    echo "--out is required" >&2; usage >&2; exit 2
fi
case "$OUT" in
    [A-Za-z]:\\*|[A-Za-z]:/*) OUT="$(wslpath -u "$OUT")" ;;
esac

need_linux_gcc() {
    local xlen
    for xlen in 32 64; do
        if [ ! -x "${TOOLCHAIN}/riscv${xlen}-unknown-linux-gnu-gcc" ]; then
            echo "missing ${TOOLCHAIN}/riscv${xlen}-unknown-linux-gnu-gcc" >&2; exit 1
        fi
    done
}

need_elf_gcc() {
    if ! command -v "$ELF_GCC" >/dev/null; then
        echo "missing ${ELF_GCC}: sudo apt-get install gcc-riscv64-unknown-elf picolibc-riscv64-unknown-elf" >&2
        exit 1
    fi
}

mkdir -p "$WORK" "$OUT"

# Clone once, then fetch and check out the pinned commit. Submodules are pinned by the superproject.
checkout() {
    local url="$1" commit="$2" dir="$3"
    if [ ! -d "$dir/.git" ]; then
        git clone --quiet "$url" "$dir"
    fi
    git -C "$dir" fetch --quiet origin
    git -C "$dir" checkout --quiet --force "$commit"
    git -C "$dir" submodule update --quiet --init --recursive
}

build_riscv_tests() {
    need_linux_gcc
    local src="${WORK}/riscv-tests"
    local dest="${OUT}/riscv-tests"
    checkout "$RISCV_TESTS_URL" "$RISCV_TESTS_COMMIT" "$src"

    # The isa Makefile builds every suite for one XLEN. -k: a suite the assembler
    # cannot build is reported below, not allowed to stop the others.
    # -ffreestanding: the linux-gnu compiler otherwise pulls in glibc headers, and
    # the sysroot has no ilp32/lp64d stubs. The tests use no C library.
    local xlen log
    local opts="-static -mcmodel=medany -fvisibility=hidden -nostdlib -nostartfiles -ffreestanding"
    for xlen in 32 64; do
        log="${WORK}/riscv-tests-rv${xlen}.log"
        make -C "${src}/isa" -k -j"$(nproc)" XLEN=${xlen} RISCV_GCC_OPTS="$opts" \
            RISCV_PREFIX="${TOOLCHAIN}/riscv${xlen}-unknown-linux-gnu-" >"$log" 2>&1 \
            || echo "rv${xlen}: some suites failed to build, see ${log}" >&2
    done

    # The -v variants run each test in U-mode under a small S-mode kernel with paging on.
    # Their env/v C code needs C library headers, which the linux-gnu sysroot cannot give
    # a freestanding build, so they are built with the bare-metal compiler and picolibc's
    # headers (nothing is linked from it: -nostdlib). Only the suites the tests run, less
    # uzba/uzbb/uzbs: the Ubuntu bare-metal GCC is 10.2, which does not know Zba, Zbb or Zbs.
    need_elf_gcc
    local vopts="-static -mcmodel=medany -fvisibility=hidden -nostdlib -nostartfiles --specs=picolibc.specs"
    local listmk="${WORK}/riscv-tests-list-v.mk"
    printf 'print-v:\n\t@echo $(foreach s,$(filter %%_v_tests,$(.VARIABLES)),$($(s)))\n' >"$listmk"
    local targets suite
    for xlen in 32 64; do
        targets=""
        for suite in ui um ua uc uf ud; do
            targets="${targets} $(make -s -C "${src}/isa" -f Makefile -f "$listmk" XLEN=${xlen} \
                RISCV_PREFIX="riscv64-unknown-elf-" print-v | tr ' ' '\n' | grep "^rv${xlen}${suite}-v-" | tr '\n' ' ')"
        done
        log="${WORK}/riscv-tests-rv${xlen}-v.log"
        # shellcheck disable=SC2086 # the target list is meant to split into words
        make -C "${src}/isa" -k -j"$(nproc)" XLEN=${xlen} RISCV_GCC_OPTS="$vopts" \
            RISCV_PREFIX="riscv64-unknown-elf-" ${targets} >"$log" 2>&1 \
            || echo "rv${xlen} -v: some tests failed to build, see ${log}" >&2
    done

    # Only the ELF files are copied: names like rv32ui-p-add, no extension.
    rm -rf "$dest"
    mkdir -p "$dest"
    local f n=0
    for f in "${src}"/isa/rv32* "${src}"/isa/rv64*; do
        # Test the name, not the path: the work folder itself contains dots.
        case "$(basename "$f")" in *.*) continue ;; esac
        [ -f "$f" ] || continue
        cp "$f" "$dest/"
        n=$((n + 1))
    done

    {
        echo "source: ${RISCV_TESTS_URL}"
        echo "commit: ${RISCV_TESTS_COMMIT}"
        echo "gcc32: $("${TOOLCHAIN}/riscv32-unknown-linux-gnu-gcc" --version | head -1)"
        echo "gcc64: $("${TOOLCHAIN}/riscv64-unknown-linux-gnu-gcc" --version | head -1)"
        echo "gcc-v: $("$ELF_GCC" --version | head -1) (the -v variants)"
        echo "built: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
        echo "files: ${n}"
    } >"${dest}/MANIFEST.txt"
    echo "riscv-tests: ${n} ELF files -> ${dest}"
}

# hello.S for RV32 and RV64: prints "Hello\n" and powers off. Small, so the ELFs are committed.
build_hello() {
    need_elf_gcc
    local dir="${ASSETS}/hello"
    "$ELF_GCC" -march=rv32imac -mabi=ilp32 -nostdlib -nostartfiles -static \
        -T "${dir}/link.ld" "${dir}/hello.S" -o "${dir}/hello-rv32.elf"
    "$ELF_GCC" -march=rv64imac -mabi=lp64 -mcmodel=medany -nostdlib -nostartfiles -static \
        -T "${dir}/link.ld" "${dir}/hello.S" -o "${dir}/hello-rv64.elf"
    echo "hello: ${dir}/hello-rv32.elf, hello-rv64.elf"
}

# The FreeRTOS QEMU virt demo (rv32imac, ilp32, picolibc), built as its Makefile ships.
build_freertos() {
    need_elf_gcc
    local src="${WORK}/freertos"
    local demo="${src}/FreeRTOS/Demo/RISC-V-Qemu-virt_GCC"
    local dest="${OUT}/freertos"
    if [ ! -d "$src/.git" ]; then
        git clone --quiet --depth 1 --branch "$FREERTOS_TAG" "$FREERTOS_URL" "$src"
    fi
    git -C "$src" fetch --quiet --depth 1 origin tag "$FREERTOS_TAG"
    git -C "$src" checkout --quiet --force "$FREERTOS_TAG"
    git -C "$src" submodule update --quiet --init --depth 1 FreeRTOS/Source
    make -C "$demo" clean >/dev/null
    make -C "$demo" -j"$(nproc)" PICOLIBC=1 >"${WORK}/freertos.log" 2>&1 \
        || { echo "freertos: build failed, see ${WORK}/freertos.log" >&2; exit 1; }
    rm -rf "$dest"
    mkdir -p "$dest"
    cp "${demo}/build/RTOSDemo.axf" "${dest}/RTOSDemo-rv32.axf"
    {
        echo "source: ${FREERTOS_URL}"
        echo "tag: ${FREERTOS_TAG}"
        echo "demo: FreeRTOS/Demo/RISC-V-Qemu-virt_GCC, make PICOLIBC=1"
        echo "gcc: $("$ELF_GCC" --version | head -1)"
        echo "built: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
    } >"${dest}/MANIFEST.txt"
    echo "freertos: ${dest}/RTOSDemo-rv32.axf"
}

# xv6-riscv for one hart, built as its own Makefile builds it: -march=rv64gc with the
# compiler's default ABI, and the supervisor timer programmed through Sstc (stimecmp). So
# the machine that runs it has F, D and Sstc, as QEMU's default rv64 hart does. This
# commit's uartintr reads ISR to acknowledge the UART interrupt; the 2022 commit f5b93ef
# did not, and runs only on a PLIC whose complete ignores the line (BUGS.md). The fs.img
# is built by xv6's mkfs on the host.
build_xv6() {
    need_elf_gcc
    local src="${WORK}/xv6-riscv"
    local dest="${OUT}/xv6"
    checkout "$XV6_URL" "$XV6_COMMIT" "$src"
    make -C "$src" clean >/dev/null
    make -C "$src" -j"$(nproc)" CPUS=1 TOOLPREFIX=riscv64-unknown-elf- \
        CC="${ELF_GCC}" kernel/kernel fs.img >"${WORK}/xv6.log" 2>&1 \
        || { echo "xv6: build failed, see ${WORK}/xv6.log" >&2; exit 1; }
    rm -rf "$dest"
    mkdir -p "$dest"
    cp "${src}/kernel/kernel" "${dest}/kernel"
    cp "${src}/fs.img" "${dest}/fs.img"
    {
        echo "source: ${XV6_URL}"
        echo "commit: ${XV6_COMMIT}"
        echo "make: CPUS=1 CC=\"${ELF_GCC}\" kernel/kernel fs.img"
        echo "gcc: $("$ELF_GCC" --version | head -1)"
        echo "built: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
    } >"${dest}/MANIFEST.txt"
    echo "xv6: ${dest}/kernel, fs.img"
}

# NuttX rv-virt:nsh64, the board's stock configuration, unchanged: one hart in M-mode, flat
# build, the 16550 console at 0x1000_0000, the CLINT timer at 10 MHz, and the device tree
# pointer in a1. NuttX turns its FPU support on by default, so it is built rv64imafdc with
# the lp64d ABI. Semihosting HostFS is compiled in but used only by a "mount -t hostfs".
# Host tools: kconfig-frontends (kconfig-tweak, kconfig-conf) and genromfs.
build_nuttx() {
    need_elf_gcc
    local tool
    for tool in kconfig-tweak kconfig-conf genromfs; do
        if ! command -v "$tool" >/dev/null; then
            echo "missing ${tool}: sudo apt-get install kconfig-frontends genromfs" >&2; exit 1
        fi
    done
    local src="${WORK}/nuttx"
    local apps="${WORK}/nuttx-apps"
    local dest="${OUT}/nuttx"
    checkout "$NUTTX_URL" "$NUTTX_TAG" "$src"
    checkout "$NUTTX_APPS_URL" "$NUTTX_TAG" "$apps"
    # NuttX shows its commit in "uname -a", as short as git thinks fit for the size of the clone.
    # Always 8 digits: the same system from every clone, and the text RiscVNuttxTests expects.
    git -C "$src" config core.abbrev 8
    make -C "$src" distclean >/dev/null 2>&1 || true
    (cd "$src" && ./tools/configure.sh -l -a ../nuttx-apps rv-virt:nsh64 && make olddefconfig) >"${WORK}/nuttx.log" 2>&1 \
        || { echo "nuttx: configure failed, see ${WORK}/nuttx.log" >&2; exit 1; }
    make -C "$src" -j"$(nproc)" >>"${WORK}/nuttx.log" 2>&1 \
        || { echo "nuttx: build failed, see ${WORK}/nuttx.log" >&2; exit 1; }
    rm -rf "$dest"
    mkdir -p "$dest"
    cp "${src}/nuttx" "${dest}/nuttx"
    {
        echo "source: ${NUTTX_URL} and ${NUTTX_APPS_URL}"
        echo "tag: ${NUTTX_TAG} (both)"
        echo "commit: $(git -C "$src" rev-parse HEAD) (nuttx), $(git -C "$apps" rev-parse HEAD) (apps)"
        echo "config: rv-virt:nsh64, unchanged"
        echo "gcc: $("$ELF_GCC" --version | head -1)"
        echo "built: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
    } >"${dest}/MANIFEST.txt"
    echo "nuttx: ${dest}/nuttx"
}

# OpenSBI fw_jump for the generic platform, for one RV64IMAC hart (no F or D, so the ISA and
# ABI are given: the default would be rv64imafdc). It jumps to the kernel at 0x80200000 with
# the device tree the boot ROM handed over.
build_opensbi() {
    need_linux_gcc
    local src="${WORK}/opensbi"
    local dest="${OUT}/opensbi"
    checkout "$OPENSBI_URL" "$OPENSBI_TAG" "$src"
    make -C "$src" distclean >/dev/null 2>&1 || true
    make -C "$src" -j"$(nproc)" CROSS_COMPILE="${TOOLCHAIN}/riscv64-unknown-linux-gnu-" PLATFORM=generic \
        PLATFORM_RISCV_ISA=rv64imac_zicsr_zifencei PLATFORM_RISCV_ABI=lp64 FW_JUMP=y FW_PAYLOAD=n FW_DYNAMIC=n \
        >"${WORK}/opensbi.log" 2>&1 \
        || { echo "opensbi: build failed, see ${WORK}/opensbi.log" >&2; exit 1; }
    rm -rf "$dest"
    mkdir -p "$dest"
    cp "${src}/build/platform/generic/firmware/fw_jump.bin" "${dest}/fw_jump-rv64.bin"
    cp "${src}/build/platform/generic/firmware/fw_jump.elf" "${dest}/fw_jump-rv64.elf"
    {
        echo "source: ${OPENSBI_URL}"
        echo "tag: ${OPENSBI_TAG}"
        echo "make: PLATFORM=generic PLATFORM_RISCV_ISA=rv64imac_zicsr_zifencei PLATFORM_RISCV_ABI=lp64 FW_JUMP=y"
        echo "gcc: $("${TOOLCHAIN}/riscv64-unknown-linux-gnu-gcc" --version | head -1)"
        echo "built: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
    } >"${dest}/MANIFEST.txt"
    echo "opensbi: ${dest}/fw_jump-rv64.bin (load at the start of RAM), fw_jump-rv64.elf (symbols)"
}

# Linux for RV64IMAC from a pinned Buildroot: the kernel the release pins, built with the
# architecture's defconfig, and a BusyBox initramfs built into the Image. Buildroot builds its
# own soft-float (lp64) toolchain. The configuration is buildroot/retrocore_riscv64_defconfig,
# and the kernel gets buildroot/retrocore_riscv64_linux.fragment on top of its defconfig (the
# virtio-gpu driver built in, for the riscv64-linux-screen machine).
# The Image is loaded at 0x80200000, where OpenSBI fw_jump jumps.
build_linux() {
    local src="${WORK}/buildroot"
    local build="${WORK}/buildroot-rv64"
    local dest="${OUT}/linux"
    local defconfig="${build}/retrocore_riscv64_defconfig"
    local fragment="${SCRIPT_DIR}/buildroot/retrocore_riscv64_linux.fragment"
    checkout "$BUILDROOT_URL" "$BUILDROOT_TAG" "$src"
    mkdir -p "$build"
    # Buildroot wants the fragment's path in the defconfig, and the path depends on where this
    # checkout is, so the defconfig it reads is the committed one plus that one line.
    { cat "${SCRIPT_DIR}/buildroot/retrocore_riscv64_defconfig"
      echo "BR2_LINUX_KERNEL_CONFIG_FRAGMENT_FILES=\"${fragment}\""; } >"$defconfig"
    # Buildroot refuses a PATH with spaces, and WSL appends the Windows PATH, which has them.
    local path="/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin"
    env PATH="$path" make -C "$src" O="$build" BR2_DEFCONFIG="$defconfig" defconfig >"${WORK}/linux.log" 2>&1 \
        || { echo "linux: defconfig failed, see ${WORK}/linux.log" >&2; exit 1; }
    # Buildroot does not rebuild a package whose configuration changed, so the kernel is
    # always configured and built again from its source (the toolchain and BusyBox are kept).
    env PATH="$path" make -C "$build" linux-dirclean >>"${WORK}/linux.log" 2>&1 \
        || { echo "linux: linux-dirclean failed, see ${WORK}/linux.log" >&2; exit 1; }
    env PATH="$path" make -C "$build" >>"${WORK}/linux.log" 2>&1 \
        || { echo "linux: build failed, see ${WORK}/linux.log" >&2; exit 1; }
    rm -rf "$dest"
    mkdir -p "$dest"
    cp "${build}/images/Image" "${dest}/Image"
    # linux-[0-9]*: the kernel's build folder, not linux-headers-*.
    cp "${build}/build/linux-"[0-9]*/vmlinux "${dest}/vmlinux"
    {
        echo "source: ${BUILDROOT_URL}"
        echo "tag: ${BUILDROOT_TAG}"
        echo "config: src/eng/scripts/riscv/buildroot/retrocore_riscv64_defconfig, kernel fragment retrocore_riscv64_linux.fragment"
        echo "kernel: $(basename "$(ls -d "${build}/build/linux-"[0-9]*)")"
        echo "built: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
    } >"${dest}/MANIFEST.txt"
    echo "linux: ${dest}/Image (load at 0x80200000, initramfs inside), vmlinux (symbols)"
}

# The stock Debian 13 riscv64 nocloud image, unmodified: the qcow2 is checked against Debian's
# SHA512SUMS, converted to a raw disk, and the kernel and initrd are read out of its root
# partition with debugfs (no mount, no root rights). The riscv64-debian machine boots the
# kernel with OpenSBI fw_jump, the initrd from the device tree, and the disk on virtio-blk.
build_debian() {
    local dir="${WORK}/debian"
    local dest="${OUT}/debian"
    mkdir -p "$dir"
    if [ ! -f "${dir}/${DEBIAN_IMAGE}" ]; then
        curl -sSfL -o "${dir}/${DEBIAN_IMAGE}.part" "${DEBIAN_URL}/${DEBIAN_IMAGE}"
        mv "${dir}/${DEBIAN_IMAGE}.part" "${dir}/${DEBIAN_IMAGE}"
    fi
    curl -sSfL "${DEBIAN_URL}/SHA512SUMS" | grep " ${DEBIAN_IMAGE}\$" >"${dir}/SHA512SUMS"
    (cd "$dir" && sha512sum -c SHA512SUMS) || { echo "debian: checksum mismatch" >&2; exit 1; }
    qemu-img convert -O raw "${dir}/${DEBIAN_IMAGE}" "${dir}/disk.raw"
    # The root file system is the first GPT partition; its offset and size come from the table.
    local start sectors
    start="$(sfdisk -J "${dir}/disk.raw" | python3 -c 'import json,sys; p=json.load(sys.stdin)["partitiontable"]["partitions"][0]; print(p["start"])')"
    sectors="$(sfdisk -J "${dir}/disk.raw" | python3 -c 'import json,sys; p=json.load(sys.stdin)["partitiontable"]["partitions"][0]; print(p["size"])')"
    dd if="${dir}/disk.raw" of="${dir}/root.img" bs=512 skip="$start" count="$sectors" status=none
    debugfs -R "dump /boot/vmlinux-${DEBIAN_KERNEL_VERSION} ${dir}/vmlinux" "${dir}/root.img" 2>/dev/null
    debugfs -R "dump /boot/initrd.img-${DEBIAN_KERNEL_VERSION} ${dir}/initrd.img" "${dir}/root.img" 2>/dev/null
    rm -f "${dir}/root.img"
    [ -s "${dir}/vmlinux" ] && [ -s "${dir}/initrd.img" ] || { echo "debian: kernel or initrd not found in the image" >&2; exit 1; }
    rm -rf "$dest"
    mkdir -p "$dest"
    cp "${dir}/vmlinux" "${dir}/initrd.img" "$dest/"
    cp "${dir}/disk.raw" "$dest/"
    {
        echo "source: ${DEBIAN_URL}/${DEBIAN_IMAGE}"
        sha512sum "${dir}/${DEBIAN_IMAGE}" | cut -d' ' -f1 | sed 's/^/sha512: /'
        echo "kernel: /boot/vmlinux-${DEBIAN_KERNEL_VERSION}"
        echo "initrd: /boot/initrd.img-${DEBIAN_KERNEL_VERSION}"
        echo "built: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
    } >"${dest}/MANIFEST.txt"
    echo "debian: kernel, initrd and disk.raw -> ${dest}"
}

# Debian 13 with XFCE for the desktop machine: a copy of the stock disk (build_debian first),
# its root partition grown to DEBIAN_DESKTOP_DISK, booted once under QEMU with systemd.run
# so a script installs the packages from snapshot.debian.org and powers off. No login and no
# root rights are needed: the script is written into the root file system with debugfs.
# The image's systemd-growfs grows the file system at boot. Nothing configures the network
# that early, so the script sets QEMU's user-network addresses itself. A user "debian" is
# made and LightDM logs it in on its own.
build_debian_desktop() {
    local src="${WORK}/debian"
    local dir="${WORK}/debian-desktop"
    local dest="${OUT}/debian-desktop"
    [ -s "${src}/disk.raw" ] && [ -s "${src}/vmlinux" ] && [ -s "${src}/initrd.img" ] \
        || { echo "debian-desktop: build debian first" >&2; exit 1; }
    rm -rf "$dir"
    mkdir -p "$dir"
    cp "${src}/disk.raw" "${dir}/disk.raw"
    qemu-img resize -q -f raw "${dir}/disk.raw" "$DEBIAN_DESKTOP_DISK"
    # The backup GPT moves to the new end; partition 1 (root) is the last one, so it can grow.
    sfdisk -q --relocate gpt-bak-std "${dir}/disk.raw"
    echo ", +" | sfdisk -q -N 1 --no-reread "${dir}/disk.raw"
    local start
    start="$(sfdisk -J "${dir}/disk.raw" | python3 -c 'import json,sys; p=json.load(sys.stdin)["partitiontable"]["partitions"]; print([x for x in p if x["node"].endswith("disk.raw1")][0]["start"])')"
    local root="${dir}/disk.raw?offset=$((start * 512))"

    cat >"${dir}/setup.sh" <<'EOF'
#!/bin/sh
set -e
echo DESKTOP-SETUP-START
# QEMU user networking: guest 10.0.2.15, gateway 10.0.2.2, DNS 10.0.2.3.
ip link set eth0 up
ip addr add 10.0.2.15/24 dev eth0
ip route add default via 10.0.2.2
mv /etc/resolv.conf /etc/resolv.conf.image
echo "nameserver 10.0.2.3" >/etc/resolv.conf
rm -f /etc/apt/sources.list.d/*.sources
cat >/etc/apt/sources.list.d/debian.sources <<SRC
Types: deb
URIs: http://snapshot.debian.org/archive/debian/@SNAPSHOT@/
Suites: trixie trixie-updates
Components: main
Signed-By: /usr/share/keyrings/debian-archive-keyring.gpg
Check-Valid-Until: no

Types: deb
URIs: http://snapshot.debian.org/archive/debian-security/@SNAPSHOT@/
Suites: trixie-security
Components: main
Signed-By: /usr/share/keyrings/debian-archive-keyring.gpg
Check-Valid-Until: no
SRC
apt-get update
DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends @PACKAGES@
useradd -m -s /bin/bash -G audio,video,plugdev debian
mkdir -p /etc/lightdm/lightdm.conf.d
cat >/etc/lightdm/lightdm.conf.d/50-retrocore-autologin.conf <<CONF
[Seat:*]
autologin-user=debian
autologin-session=xfce
CONF
systemctl set-default graphical.target
apt-get clean
rm /etc/resolv.conf
mv /etc/resolv.conf.image /etc/resolv.conf
dpkg-query -W -f '${Package} ${Version}\n' >/root/packages.txt
# This boot gave the image a machine-id; put back what the stock image ships, so each machine
# made from it gets its own and its first boot is a first boot (systemd-firstboot runs).
echo uninitialized >/etc/machine-id
echo DESKTOP-SETUP-OK
EOF
    sed -i "s/@SNAPSHOT@/${DEBIAN_SNAPSHOT}/g; s/@PACKAGES@/${DEBIAN_DESKTOP_PACKAGES}/" "${dir}/setup.sh"
    debugfs -w -R "write ${dir}/setup.sh /root/setup.sh" "$root" >/dev/null
    debugfs -w -R "set_inode_field /root/setup.sh mode 0100755" "$root" >/dev/null

    timeout 4h qemu-system-riscv64 -M virt -cpu rv64 -smp 4 -m 2G -bios default \
        -kernel "${src}/vmlinux" -initrd "${src}/initrd.img" \
        -append "root=PARTUUID=${DEBIAN_ROOT_PARTUUID} rw console=ttyS0 systemd.firstboot=off systemd.run=/root/setup.sh systemd.run_success_action=poweroff systemd.run_failure_action=poweroff" \
        -drive file="${dir}/disk.raw",format=raw,if=virtio \
        -netdev user,id=n0 -device virtio-net-device,netdev=n0 \
        -display none -monitor none -serial stdio </dev/null >"${dir}/console.txt" 2>&1 || true
    grep -aq DESKTOP-SETUP-OK "${dir}/console.txt" \
        || { echo "debian-desktop: the install did not finish, see ${dir}/console.txt" >&2; exit 1; }

    debugfs -R "dump /boot/vmlinux-${DEBIAN_KERNEL_VERSION} ${dir}/vmlinux" "$root" 2>/dev/null
    debugfs -R "dump /boot/initrd.img-${DEBIAN_KERNEL_VERSION} ${dir}/initrd.img" "$root" 2>/dev/null
    debugfs -R "dump /root/packages.txt ${dir}/packages.txt" "$root" 2>/dev/null
    [ -s "${dir}/vmlinux" ] && [ -s "${dir}/initrd.img" ] || { echo "debian-desktop: kernel or initrd not found" >&2; exit 1; }
    rm -rf "$dest"
    mkdir -p "$dest"
    cp "${dir}/vmlinux" "${dir}/initrd.img" "${dir}/disk.raw" "${dir}/packages.txt" "$dest/"
    {
        echo "base: ${DEBIAN_URL}/${DEBIAN_IMAGE}"
        echo "snapshot: http://snapshot.debian.org/archive/debian/${DEBIAN_SNAPSHOT}/"
        echo "packages: ${DEBIAN_DESKTOP_PACKAGES} (--no-install-recommends; every installed version in packages.txt)"
        echo "disk: ${DEBIAN_DESKTOP_DISK}, root partition grown"
        echo "user: debian, logged in by LightDM"
        echo "kernel: /boot/vmlinux-${DEBIAN_KERNEL_VERSION}"
        echo "initrd: /boot/initrd.img-${DEBIAN_KERNEL_VERSION}"
        echo "qemu: $(qemu-system-riscv64 --version | head -1)"
        echo "built: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
    } >"${dest}/MANIFEST.txt"
    echo "debian-desktop: kernel, initrd and disk.raw (${DEBIAN_DESKTOP_DISK}) -> ${dest}"
}

# Berkeley SoftFloat with the RISCV specialization (canonical NaN, RISC-V's integer results for
# invalid conversions, tininess after rounding) and TestFloat's testfloat_gen linked against it.
# testfloat_gen writes level-1 vectors for the f16/f32/f64 functions the Common.SoftFloat package
# translates: one file per function and rounding mode, and for conversions to an integer one
# file per rounding mode with and without the inexact flag. Functions that never round get one
# file. One-operand functions also get a level-2 file (level 1 gives sqrt only 600 cases).
# Each line is: operands, expected result, expected flags, all hex. The files are gzipped: the
# mulAdd vectors alone are 6,133,248 lines per rounding mode.
# SOFTFLOAT_OPTS leaves out SOFTFLOAT_FAST_DIV32TO16 and SOFTFLOAT_FAST_DIV64TO32, which the
# stock Makefile sets: without them the reciprocal approximation is the table-driven one, which
# is the code the C# translation carries. TestFloat itself has no specialization setting; its
# expected NaNs come from the SoftFloat library it links.
build_testfloat() {
    local sfsrc="${WORK}/berkeley-softfloat-3"
    local tfsrc="${WORK}/berkeley-testfloat-3"
    local dest="${OUT}/softfloat"
    local log="${WORK}/testfloat.log"
    local tmp="${WORK}/testfloat-vectors.tmp"
    local sfopts="-DSOFTFLOAT_ROUND_ODD -DINLINE_LEVEL=5"
    checkout "$SOFTFLOAT_URL" "$SOFTFLOAT_COMMIT" "$sfsrc"
    checkout "$TESTFLOAT_URL" "$TESTFLOAT_COMMIT" "$tfsrc"
    local sfbuild="${sfsrc}/build/Linux-x86_64-GCC"
    local tfbuild="${tfsrc}/build/Linux-x86_64-GCC"
    {
        make -C "$sfbuild" clean
        make -C "$sfbuild" -j"$(nproc)" SPECIALIZE_TYPE=RISCV SOFTFLOAT_OPTS="$sfopts"
        make -C "$tfbuild" clean
        make -C "$tfbuild" -j"$(nproc)" SOFTFLOAT_DIR="$sfsrc" testfloat_gen
    } >"$log" 2>&1 || { echo "testfloat: build failed, see ${log}" >&2; exit 1; }
    local gen="${tfbuild}/testfloat_gen"

    rm -rf "$dest"
    mkdir -p "$dest"
    local modes="near_even minMag min max near_maxMag"
    local rounding2="f32_add f32_sub f32_mul f32_div f32_mulAdd
        f64_add f64_sub f64_mul f64_div f64_mulAdd
        f16_add f16_sub f16_mul f16_div f16_mulAdd"
    local rounding1="f32_sqrt f64_sqrt f64_to_f32
        i32_to_f32 ui32_to_f32 i64_to_f32 ui64_to_f32 i64_to_f64 ui64_to_f64
        f16_sqrt f32_to_f16 f64_to_f16 i32_to_f16 ui32_to_f16 i64_to_f16 ui64_to_f16"
    local toint="f32_to_i32 f32_to_ui32 f32_to_i64 f32_to_ui64
        f64_to_i32 f64_to_ui32 f64_to_i64 f64_to_ui64
        f16_to_i32 f16_to_ui32 f16_to_i64 f16_to_ui64"
    local compare="f32_eq f32_lt f32_le f32_eq_signaling f32_lt_quiet f32_le_quiet
        f64_eq f64_lt f64_le f64_eq_signaling f64_lt_quiet f64_le_quiet
        f16_eq f16_lt f16_le f16_eq_signaling f16_lt_quiet f16_le_quiet"
    local exact1="f32_to_f64 i32_to_f64 ui32_to_f64 f16_to_f32 f16_to_f64"
    local fn mode level n=0 lines=0
    : >"${dest}/COUNTS.txt"
    # gen_one FILE LEVEL ARGS...: writes FILE.gz and lists it in COUNTS.txt with its line
    # count and the command that made it.
    gen_one() {
        local file="$1" lvl="$2"; shift 2
        "$gen" -level "$lvl" -tininessafter "$@" >"$tmp"
        local c
        c="$(wc -l <"$tmp")"
        gzip -6 -c "$tmp" >"${dest}/${file}.gz"
        echo "${file}.gz ${c} testfloat_gen -level ${lvl} -tininessafter $*" >>"${dest}/COUNTS.txt"
        n=$((n + 1))
        lines=$((lines + c))
    }
    for fn in $rounding2; do
        for mode in $modes; do
            gen_one "${fn}-${mode}-l1.tv" 1 "-r${mode}" "$fn"
        done
    done
    for level in 1 2; do
        for fn in $rounding1; do
            for mode in $modes; do
                gen_one "${fn}-${mode}-l${level}.tv" "$level" "-r${mode}" "$fn"
            done
        done
        for fn in $toint; do
            for mode in $modes; do
                gen_one "${fn}-${mode}-exact-l${level}.tv" "$level" "-r${mode}" -exact "$fn"
                gen_one "${fn}-${mode}-notexact-l${level}.tv" "$level" "-r${mode}" -notexact "$fn"
            done
        done
        for fn in $exact1; do
            gen_one "${fn}-l${level}.tv" "$level" "$fn"
        done
    done
    for fn in $compare; do
        gen_one "${fn}-l1.tv" 1 "$fn"
    done
    rm -f "$tmp"

    {
        echo "softfloat: ${SOFTFLOAT_URL}"
        echo "softfloat commit: ${SOFTFLOAT_COMMIT}"
        echo "softfloat make: SPECIALIZE_TYPE=RISCV SOFTFLOAT_OPTS=\"${sfopts}\" (build/Linux-x86_64-GCC)"
        echo "testfloat: ${TESTFLOAT_URL}"
        echo "testfloat commit: ${TESTFLOAT_COMMIT}"
        echo "testfloat make: testfloat_gen (build/Linux-x86_64-GCC)"
        echo "gcc: $(gcc --version | head -1)"
        echo "built: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
        echo "files: ${n}"
        echo "vectors: ${lines}"
        echo "per file: COUNTS.txt (file, vectors, command)"
    } >"${dest}/MANIFEST.txt"
    echo "testfloat: ${n} vector files, ${lines} vectors -> ${dest}"
}

# The riscv-arch-test ELFs for this hart. The config folder states what the hart implements; the
# framework generates the tests for those extensions, runs each on Sail with that config to get
# the expected values, and builds self-checking ELFs that print their verdict on the UART and
# write tohost (1 = pass, 3 = fail). RiscVArchTests in Machines.RiscV runs them.
build_archtest() {
    local aw="${ARCHTEST_WORK:-${WORK}/riscv-arch-test}"
    local cfgdir="${SCRIPT_DIR}/arch-test/retrocore-rv64gc"
    local name="retrocore-rv64gc"
    local dest="${OUT}/riscv-arch-test/${name}"
    local log="${aw}/archtest.log"
    if ! command -v mise >/dev/null && [ ! -x "${HOME}/.local/bin/mise" ]; then
        echo "missing mise: curl https://mise.jdx.dev/install.sh | sh" >&2; exit 1
    fi
    mkdir -p "$aw"
    local gccdir="${aw}/riscv-gcc-${ARCHTEST_GCC_RELEASE}"
    if [ ! -x "${gccdir}/riscv/bin/riscv64-unknown-elf-gcc" ]; then
        mkdir -p "$gccdir"
        curl -fsSL -o "${gccdir}/gcc.tar.xz" "$ARCHTEST_GCC_URL"
        tar xJf "${gccdir}/gcc.tar.xz" -C "$gccdir" && rm "${gccdir}/gcc.tar.xz"
    fi
    local saildir="${aw}/sail-${SAIL_VERSION}"
    if [ ! -x "${saildir}/sail-riscv-Linux-x86_64/bin/sail_riscv_sim" ]; then
        mkdir -p "$saildir"
        curl -fsSL "$SAIL_URL" | tar xz -C "$saildir"
    fi
    checkout "$ARCHTEST_URL" "$ARCHTEST_COMMIT" "${aw}/repo"

    # make runs in a clean PATH: the toolchain, Sail and mise, and nothing from Windows.
    local path="${gccdir}/riscv/bin:${saildir}/sail-riscv-Linux-x86_64/bin:${HOME}/.local/bin:/usr/local/bin:/usr/bin:/bin"
    rm -rf "${aw}/work"
    (
        cd "${aw}/repo"
        export PATH="$path"
        mise trust .mise.toml
        mise install
        mise exec -- make CONFIG_FILES="${cfgdir}/test_config.yaml" WORKDIR="${aw}/work" FAST=True
    ) >"$log" 2>&1 || { echo "archtest: build failed, see ${log}" >&2; exit 1; }

    rm -rf "$dest"
    mkdir -p "$dest"
    local elfs="${aw}/work/${name}/elfs"
    (cd "$elfs" && find . -name '*.elf' -print0 | cpio -0 -pdm --quiet "$dest")
    local n
    n="$(find "$dest" -name '*.elf' | wc -l)"
    {
        echo "source: ${ARCHTEST_URL}"
        echo "commit: ${ARCHTEST_COMMIT}"
        echo "sail: ${SAIL_URL}"
        echo "gcc: $("${gccdir}/riscv/bin/riscv64-unknown-elf-gcc" --version | head -1) (${ARCHTEST_GCC_URL})"
        echo "config: src/eng/scripts/riscv/arch-test/${name}"
        echo "built: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
        echo "files: ${n}"
    } >"${dest}/MANIFEST.txt"
    echo "archtest: ${n} ELF files -> ${dest}"
}

case "$ONLY" in
    all) build_riscv_tests; build_hello; build_freertos; build_xv6; build_nuttx; build_opensbi; build_linux; build_testfloat ;;
    archtest) build_archtest ;;
    testfloat) build_testfloat ;;
    debian) build_debian ;;
    debian-desktop) build_debian_desktop ;;
    opensbi) build_opensbi ;;
    linux) build_linux ;;
    riscv-tests) build_riscv_tests ;;
    hello) build_hello ;;
    freertos) build_freertos ;;
    xv6) build_xv6 ;;
    nuttx) build_nuttx ;;
    *) echo "unknown guest set: $ONLY" >&2; exit 2 ;;
esac
