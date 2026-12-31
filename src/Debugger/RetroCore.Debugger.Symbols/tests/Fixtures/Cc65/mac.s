; A macro used twice.
.macro  paint colour
        lda #colour
        sta $D020
.endmacro
        .code
        .export _paint
_paint: paint 1
        paint 2
        rts
table:  .byte 1,2,3
