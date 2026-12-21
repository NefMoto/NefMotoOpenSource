; Extended data logging stubs. Source for
; Communication/Resources/KWP2000DataLoggingFunctions.bin.
; Build with make in this directory. Compare with make test.
; The checked-in .bin is the image the host uploads.
;
; First 0x7C bytes: define-variables handler (service 0xBD), ends in RETS.
; Rest: read-variables handler. Host patches, in
; SetupExtendedDataLoggingOperation:
;   MSG_DATA     0x1112  first data byte of the current message
;   MSG_LEN      0x3334  data byte count
;   VAR_OFF      0x5556  variable-definition buffer offset
;   VAR_SEG      0x6666  variable-definition buffer segment
;   CURRENT_SID  0x7778  current service id address
;   COMM_FLAGS   0x8888  communication flags word
;
; On entry R12 points at the KWP response write pointer. Define writes the
; echoed service id (bit 6 set) and a status byte there. Read appends samples
; at R12. Bit 7 of a definition address selects a word read.

MSG_DATA EQU 01112h
MSG_LEN EQU 03334h
VAR_OFF EQU 05556h
VAR_SEG EQU 06666h
CURRENT_SID EQU 07778h
COMM_FLAGS EQU 08888h

; ---- define variables (0x7C bytes) ----
define:
        MOV [-R0], R11
        MOV [-R0], R10
        MOV [-R0], R6
        MOV [-R0], R3
        MOV R4, MSG_DATA
        ADD R4, #1  ; skip the service id
        MOVB RL6, MSG_LEN
        SUBB RL6, #1
        MOV R10, #VAR_OFF
        MOV R11, #VAR_SEG
        MOVB RH6, #0
        EXTS R11, #2
        MOVB [R10], RH6  ; clear the 4-byte header
        MOVB [R10+#1], RH6
        EXTS R11, #2
        MOVB [R10+#2], RH6
        MOVB [R10+#3], RH6
        ADD R10, #4
        JMPR cc_UC, def_test
def_byte:
        MOVB RL3, [R4+]
        CMPB RH6, #0
        JMPR cc_NZ, def_store
        CMPB RL3, #054h  ; first payload byte is the count, max 0x54
        JMPR cc_C, def_store
        MOVB RL3, #054h
def_store:
        EXTS R11, #1
        MOVB [R10], RL3
        ADD R10, #1
        ADDB RH6, #1
def_test:
        CMPB RH6, RL6
        JMPR cc_NZ, def_byte
        MOV R10, #00800h
        OR COMM_FLAGS, R10
        MOVB RL6, CURRENT_SID
        ORB RL6, #040h
        MOVB [R12], RL6
        MOV R10, #VAR_OFF
        EXTS R11, #1
        MOVB RL6, [R10+#4]  ; stored count
        MOVB [R12+#1], RL6
        MOV R4, #2  ; response length
        MOV R3, [R0+]
        MOV R6, [R0+]
        MOV R10, [R0+]
        MOV R11, [R0+]
        RETS

; ---- read variables ----
read:
        MOV [-R0], R11
        MOV [-R0], R10
        MOV [-R0], R7
        MOV [-R0], R6
        MOV [-R0], R5
        MOV [-R0], R3
        MOV [-R0], R12
        MOV R10, #VAR_OFF
        MOV R11, #VAR_SEG
        MOV R6, #04000h
        AND R6, COMM_FLAGS
        JMPR cc_NZ, read_loop_init
        MOV R4, MSG_DATA
        MOVB RH5, [R4+#1]
        MOVB RL5, #0
        MOVB RH6, [R4+#2]
        MOVB RL6, [R4+#3]
        EXTS R11, #2
        MOVB [R10], RH5
        MOVB [R10+#1], RL5
        EXTS R11, #2
        MOVB [R10+#2], RH6
        MOVB [R10+#3], RL6
        MOVB RL6, CURRENT_SID
        ORB RL6, #040h
        MOVB [R12], RL6
read_loop_init:
        ADD R12, #1
        EXTS R11, #2
        MOVB RH5, [R10+]
        MOVB RL5, [R10+]
        EXTS R11, #3
        MOVB RH6, [R10+]  ; start index
        MOVB RL6, [R10+]  ; end index
        MOVB RL7, [R10+]  ; count
        ADDB RL6, RH6
        CMPB RL6, RL7
        JMPR cc_NC, read_have_end
        MOVB RL7, RL6
read_have_end:
        MOVB RL6, RH6
        ADDB RL6, RH5  ; end = start + requested span, clipped
        CMPB RL7, RL6
        JMPR cc_NC, read_clipped
        MOVB RL6, RL7
read_clipped:
        MOVBZ R5, RL5
        ADD R12, R5  ; advance the response pointer by RL5
        MOVBZ R4, RH6
        ADD R10, R4
        SHL R4, #1
        ADD R10, R4  ; each definition is 3 bytes
        JMPR cc_UC, read_test
read_one:
        EXTS R11, #3
        MOVB RL5, [R10+]  ; flags / high address
        MOVB RH4, [R10+]
        MOVB RL4, [R10+]
        JBC R5.7, read_word
        EXTS R5, #1
        MOVB RL3, [R4]
        MOVB [R12], RL3
        ADD R12, #1
        JMPR cc_UC, read_next
read_word:
        EXTS R5, #2
        MOVB RL3, [R4+]
        MOVB RH3, [R4]
        MOVB [R12], RL3
        MOVB [R12+#1], RH3
        ADD R12, #2
read_next:
        ADDB RH6, #1
read_test:
        CMPB RH6, RL6
        JMPR cc_C, read_one
        MOV R4, R12
        SUB R4, [R0+]  ; bytes written, minus saved start R12
        CMPB RH6, RL7
        JMPR cc_NC, read_done
        MOV R10, #VAR_OFF
        SUB R4, #1
        EXTS R11, #2
        MOVB [R10+#1], RL4  ; resume index
        MOVB [R10+#2], RH6
        MOV R10, #04000h
        OR COMM_FLAGS, R10  ; more data pending
        MOV R4, #0
        JMPR cc_UC, read_restore
read_done:
        MOV R10, #0BFFFh
        AND COMM_FLAGS, R10
        MOV R10, #00800h
        OR COMM_FLAGS, R10
read_restore:
        MOV R3, [R0+]
        MOV R5, [R0+]
        MOV R6, [R0+]
        MOV R7, [R0+]
        MOV R10, [R0+]
        MOV R11, [R0+]
        RETS
