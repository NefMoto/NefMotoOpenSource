; MiniMon runtime uploaded at 0xFA60. Source for Communication/Resources/MINIMONK.bin.
; Build with make in this directory. Compare with make test.
; The checked-in .bin is the image the host uploads.
;
; Command bytes match BootstrapInterface: 0x31 EINIT, 0x32 reset, 0x33 checksum,
; 0x41 GO, 0x82 write word, 0x84 write block, 0x85 read block, 0x93 test comm,
; 0x9F call driver, 0xCD read word. RH0 is the TX byte, RL0 the RX byte, RH5
; the command. RL5 is the running XOR checksum. R1:R2 is a 24-bit address
; (R2 high). map_addr turns that into DPP2 and a 0x8000-page offset in R6.

        ORG 0FA60h

        BCLR S0RIC.7
        BCLR S0TIC.7
        MOVB RH0, #3  ; I_APPLICATION_STARTED
        CALLR putc
cmdloop:
        CALLR getc
        MOVB RH5, RL0  ; command
        MOVB RH0, #0AAh  ; A_ACK1
        CALLR putc
        MOVB RH0, #0EAh  ; A_ACK2, sent by most paths
        CMPB RH5, #031h  ; C_EINIT
        JMPR cc_NZ, not_einit
        EINIT
        JMPR cc_UC, send_ack2
not_einit:
        CMPB RH5, #093h  ; C_TEST_COMM
        JMPR cc_NZ, not_test
        JMPR cc_UC, send_ack2
not_test:
        CMPB RH5, #032h  ; C_SWRESET
        JMPR cc_NZ, not_reset
        CALLR putc  ; A_ACK2, then reset
        SRST
not_reset:
        CMPB RH5, #033h  ; C_GETCHECKSUM
        JMPR cc_NZ, not_csum
        MOVB RH0, RL5
        CALLR putc
        MOVB RH0, #0EAh
        JMPR cc_UC, send_ack2
not_csum:
        CMPB RH5, #084h  ; C_WRITE_BLOCK
        JMPR cc_NZ, not_write
        MOVB RL5, #0
        CALLR get_addr
        CALLR get_len
write_loop:
        CMPD1 R3, #0  ; compare, then R3 -= 1
        JMPR cc_NZ, write_byte
        JMPR cc_UC, send_ack2
write_byte:
        CALLR getc
        MOVB RL4, RL0
        XORB RL5, RL4
        CALLR map_addr
        MOV R12, R6
        BCLR R12.0  ; word-aligned address
        MOV R7, [R12]
        JB R6.0, write_odd
        AND R7, #0FF00h
        ORB RL7, RL4
        JMPR cc_UC, write_store
write_odd:
        AND R7, #000FFh
        ORB RH7, RL4
write_store:
        MOV [R12], R7
        MOVB RH4, [R6]
        CMPB RH4, RL4
        JMPR cc_NZ, write_fail
        JMPR cc_UC, write_loop
write_fail:
        MOVB RH0, #011h  ; verify failed; still consume the block
        JMPR cc_UC, write_loop
not_write:
        CMPB RH5, #085h  ; C_READ_BLOCK
        JMPR cc_NZ, not_read
        MOVB RL5, #0
        CALLR get_addr
        CALLR get_len
read_loop:
        CMPD1 R3, #0
        JMPR cc_NZ, read_byte
        MOVB RH0, #0EAh
        JMPR cc_UC, send_ack2
read_byte:
        CALLR map_addr
        MOVB RH0, [R6]
        XORB RL5, RH0
        CALLR putc
        JMPR cc_UC, read_loop
not_read:
        CMPB RH5, #041h  ; C_GO
        JMPR cc_NZ, not_go
        CALLR get_addr
        CALLR putc  ; A_ACK2 still in RH0
        PUSH R2
        PUSH R1
        RETS
not_go:
        CMPB RH5, #0CDh  ; C_READ_WORD
        JMPR cc_NZ, not_readw
        CALLR get_addr
        CALLR map_addr
        MOV R3, [R6]
        MOVB RH0, RL3
        CALLR putc
        MOVB RH0, RH3
        CALLR putc
        MOVB RH0, #0EAh
        JMPR cc_UC, send_ack2
not_readw:
        CMPB RH5, #082h  ; C_WRITE_WORD
        JMPR cc_NZ, check_call
        CALLR get_addr
        CALLR get_len  ; low byte in RL3, high in RH3
        CALLR map_addr
        MOV [R6], R3
        ; fall through: A_ACK2 is still in RH0
send_ack2:
        CALLR putc
cmd_done:
        JMPR cc_UC, cmdloop

putc:
        MOVB S0TBUF, RH0
wait_echo:
        JNB S0RIC.7, wait_echo  ; K-line echo of the transmitted byte
        BCLR S0RIC.7
        BCLR S0TIC.7
        RET

getc:
        SRVWDT
        JNB S0RIC.7, getc
        BCLR S0RIC.7
        MOVB RL0, S0RBUF
        RET

check_call:
        CMPB RH5, #09Fh  ; C_CALL_FUNCTION
        JMPR cc_NZ, cmd_done
        CALLR get_addr
        CALLR get_call_args  ; 16 bytes into the user stack window
        CALLR call_driver  ; driver RETS to send_call_result
; Fake a far call: RETS to R2:R1. This stub is 16 bytes, so the POP of the
; CALLR return plus 0x10 is send_call_result.
call_driver:
        POP R7
        ADD R7, #010h
        PUSH CSP
        PUSH R7
        PUSH R2
        PUSH R1
        RETS
send_call_result:
        CALLR put_call_result
        MOVB RH0, #0EAh
        JMPR cc_UC, send_ack2

get_addr:
        CALLR getc
        MOVB RL1, RL0
        CALLR getc
        MOVB RH1, RL0
        CALLR getc
        MOVB RL2, RL0
        MOVB RH2, #0
        RET

get_len:
        CALLR getc
        MOVB RL3, RL0
        CALLR getc
        MOVB RH3, RL0
        RET

; R1:R2 -> DPP2 and R6. Increments the 24-bit address.
map_addr:
        MOV R6, R1
        MOV R7, R2
        SHR R6, #0Eh
        SHL R7, #2
        OR R7, R6
        MOV DPP2, R7
        MOV R6, R1
        ADD R1, #1
        ADDC R2, #0
        AND R6, #03FFFh
        OR R6, #08000h
        RET

get_call_args:
        MOV R6, CP
        ADD R6, #010h
        MOV R7, #0
arg_loop:
        CALLR getc
        MOVB [R6], RL0
        ADD R6, #1
        CMPI1 R7, #0Fh
        JMPR cc_NZ, arg_loop
        RET

put_call_result:
        MOV R6, CP
        ADD R6, #010h
        MOV R7, #0
res_loop:
        MOVB RH0, [R6]
        CALLR putc
        ADD R6, #1
        CMPI1 R7, #0Fh
        JMPR cc_NZ, res_loop
        RET
