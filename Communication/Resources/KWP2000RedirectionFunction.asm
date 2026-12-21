; KWP service-table redirect stub. Source for
; Communication/Resources/KWP2000RedirectionFunction.bin.
; Build with make in this directory. Compare with make test.
; The checked-in .bin is the image the host uploads.
;
; Host patches CURRENT_SID (0xDEAD) and TABLE_PAGE (0x03EF) in
; RelocateMessageHandlingTableOperation. The stub maps the current service
; id through the original index table, then RETS to the original handler.
; Bit 7 of the service id is copied to bit 6 so the index is 0-127.

CURRENT_SID EQU 0DEADh  ; patched: address of the current service id
TABLE_PAGE EQU 003EFh  ; patched: page of the original tables
INDEX_TABLE EQU 0DEADh  ; patched: offset of the original index table
FUNC_TABLE EQU 0DEADh  ; patched: offset of the original function table

        MOV [-R0], R11
        MOV [-R0], R10
        MOVB RL5, CURRENT_SID
        BMOV R5.6, R5.7  ; fold service-id bit 7 into bit 6
        AND R5, #07Fh
        EXTP #TABLE_PAGE, #1
        MOVB RL4, [R5+#INDEX_TABLE]
        MOVBZ R10, RL4
        SHL R10, #2  ; function table entries are 4 bytes
        ADD R10, #FUNC_TABLE
        EXTP #TABLE_PAGE, #2
        MOV R4, [R10+]  ; handler offset
        MOV R5, [R10]  ; handler segment
        MOV R10, [R0+]
        MOV R11, [R0+]
        PUSH R5
        PUSH R4
        RETS
