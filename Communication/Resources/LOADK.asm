; Bootstrap second stage uploaded at 0xFA40. C167 BSL stores these 32 bytes
; and sets SP to 0xFA40. Source for Communication/Resources/LOADK.bin.
; Build with make in this directory. Compare with make test.
; The checked-in .bin is the image the host uploads.
;
; Sends 0x01 (I_LOADER_STARTED), waits for the K-line echo, receives MiniMon
; into 0xFA60-0xFBE9, then jumps to 0xFA60. S0RIC.7 is the receive flag; on
; this half-duplex wire the echo of a transmitted byte sets the same flag.

        ORG 0FA40h
        MOV S0TBUF, #1  ; I_LOADER_STARTED
wait_tx:
        JNB S0RIC.7, wait_tx  ; wait for the echo of 0x01
        MOV R0, #0FA60h  ; MiniMon load address
recv:
        BCLR S0RIC.7
wait_rx:
        JNB S0RIC.7, wait_rx
        MOVB [R0], S0RBUF
        CMPI1 R0, #0FBE9h  ; last MiniMon byte; R0 increments
        JMPR cc_NZ, recv
        JMPA cc_UC, 0FA60h
