# Prints "Hello\n" on the NS16550A at 0x1000_0000, then powers the machine off
# through the QEMU virt test device at 0x0010_0000 (0x5555 = pass).
# Built by Nuget/scripts/riscv/build-guests.sh --only hello. Runs on RV32 and RV64.

    .equ UART, 0x10000000
    .equ LSR, 5                 # line status register
    .equ THRE, 0x20             # transmit holding register empty
    .equ TEST, 0x00100000
    .equ PASS, 0x5555

    .section .text.init
    .globl _start
_start:
    li      t0, UART
    la      t1, message
next:
    lbu     t2, 0(t1)
    beqz    t2, done
wait:
    lbu     t3, LSR(t0)
    andi    t3, t3, THRE
    beqz    t3, wait
    sb      t2, 0(t0)
    addi    t1, t1, 1
    j       next
done:
    li      t0, TEST
    li      t1, PASS
    sw      t1, 0(t0)
halt:
    wfi
    j       halt

    .section .rodata
message:
    .asciz  "Hello\n"
