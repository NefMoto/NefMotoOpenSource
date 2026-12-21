# Build the .bin images in this directory from their sources.
# make test assembles each source and compares it with the .bin.

ASM := c167asm.py
ASM_SRCS := $(wildcard *.asm)
A66_SRCS := $(wildcard *.a66)
BINS := $(ASM_SRCS:.asm=.bin) $(A66_SRCS:.a66=.bin)

.PHONY: all test

all: $(BINS)

FX00Bx_Driver.bin: A29fx00Bx.equ
FX00B_Simos3Driver.bin: A29fx00Bx.equ

%.bin: %.asm
	python3 $(ASM) -o $@ $<

%.bin: %.a66
	python3 $(ASM) -o $@ $<

test:
	@status=0; \
	for src in $(ASM_SRCS) $(A66_SRCS); do \
		bin=$${src%.*}.bin; \
		tmp=$$(mktemp); \
		if [ ! -f "$$bin" ]; then \
			echo "missing $$bin for $$src"; \
			status=1; \
		elif ! python3 $(ASM) -o $$tmp $$src; then \
			status=1; \
		elif ! cmp $$tmp $$bin; then \
			status=1; \
		fi; \
		rm -f $$tmp; \
	done; \
	if [ $$status -eq 0 ]; then \
		echo "Resource images match their sources."; \
	fi; \
	exit $$status
