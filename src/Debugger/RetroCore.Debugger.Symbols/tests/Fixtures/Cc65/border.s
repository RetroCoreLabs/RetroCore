; Counts through the border colours of the Commodore 64.
        .include "vic.inc"

        .segment "CODE"

; Sets the picture up, then runs for ever.
start:  lda #COLOR_BLACK        ; black screen
        sta VIC_BG
        ldx #0                  ; the first colour

loop:   jsr next_colour
        jsr wait
        jmp loop

; Puts the colour in X on the border and moves on to the next one.
next_colour:
        stx VIC_BORDER
        inx
        cpx #16                 ; sixteen colours in all
        bne done
        ldx #0
done:   rts

; Waits for the bottom of the picture.
wait:   lda VIC_RASTER
        cmp #250
        bne wait
        rts
