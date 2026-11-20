# Makefile for NefMotoECUFlasher
# Requires: bash (Cygwin/MSYS/Git Bash) and dotnet
CONFIG ?= Debug

# NEVER export VERSION: the SDK will use it (incorrectly) as a version expected to be sanitized to 1.2.3.4
FULL_VERSION ?= $(shell git describe --tags --abbrev=4 --always --dirty)

# Same source as Directory.Build.props <NetTfm>
NET_TFM := $(shell sed -n 's/.*<NetTfm>\([^<]*\)<\/NetTfm>.*/\1/p' Directory.Build.props | head -1)
ifeq ($(strip $(NET_TFM)),)
$(error Could not read NetTfm from Directory.Build.props)
endif
DOTNET_MAJOR := $(shell echo "$(NET_TFM)" | sed -n 's/^net\([0-9][0-9]*\).*/\1/p')

DEBUG_DIR := ECUFlasher/bin/msil/Debug
RELEASE_DIR := ECUFlasher/bin/msil/Release

INSTALLER := Installer/bin/Release/NefMotoECUFlasher-$(FULL_VERSION).msi
PUBLISH_DIR := publish/NefMotoECUFlasher
# Host RID when RID is unset. Cygwin/MSYS/Git Bash uname -s includes a version suffix.
uname_s := $(shell uname -s)
uname_m := $(shell uname -m)
rid_Linux_x86_64 := linux-x64
rid_Linux_amd64 := linux-x64
rid_Linux_aarch64 := linux-arm64
rid_Linux_arm64 := linux-arm64
rid_Darwin_x86_64 := osx-x64
rid_Darwin_arm64 := osx-arm64
rid_win_x86_64 := win-x64
rid_win_amd64 := win-x64
rid_win_aarch64 := win-arm64
rid_win_arm64 := win-arm64
ifneq ($(filter CYGWIN% MSYS% MINGW%,$(uname_s)),)
host_os := win
else
host_os := $(uname_s)
endif
RID ?= $(rid_$(host_os)_$(uname_m))
ECUFLASH_PUBLISH_DIR := publish/ecuflash-$(RID)
ECUFLASH_TARBALL := publish/ecuflash-$(FULL_VERSION)-$(RID).tar.gz
ECUFLASH_BIN := ecuflash
ifneq ($(filter win-%,$(RID)),)
ECUFLASH_BIN := ecuflash.exe
endif
AVALONIA_PROJ := ECUFlasher.Avalonia/NefMotoECUFlasher.Avalonia.csproj

.PHONY: all debug release test clean installer publish ecuflash run-avalonia help force

all: debug

debug $(DEBUG_DIR)/NefMotoECUFlasher.exe: force
	@$(MAKE) CONFIG=Debug build

release $(RELEASE_DIR)/NefMotoECUFlasher.exe: force
	@$(MAKE) CONFIG=Release build

ecuflash/bin/Release/ecuflash.exe: $(RELEASE_DIR)/NefMotoECUFlasher.exe
	@test -f $@ || { echo "missing $@"; exit 1; }

test: build
	@$(MAKE) -C Communication/Resources test
	@echo "Running tests ($(CONFIG))..."
	@dotnet test Tests/NefMotoOpenSource.Tests.csproj --configuration $(CONFIG) --no-build --verbosity normal

bench: build
	@echo "Live bench ($(CONFIG)). One cable, ECU on."
	@NEF_BENCH=1 dotnet test Tests/NefMotoOpenSource.Tests.csproj --configuration $(CONFIG) --no-build --verbosity normal --filter Category=Live

build:
	@echo "Building with dotnet ($(CONFIG))..."
	FULL_VERSION=$(FULL_VERSION) dotnet build ECUFlasher.sln --configuration $(CONFIG) --verbosity minimal

installer $(INSTALLER): $(RELEASE_DIR)/NefMotoECUFlasher.exe ecuflash/bin/Release/ecuflash.exe Installer/Product.wxs Installer/ecuflash.cmd Makefile Directory.Build.props .config/dotnet-tools.json Installer/installer.ps1
	@echo "Building $(INSTALLER) ($(FULL_VERSION), $(NET_TFM))..."
	@FULL_VERSION=$(FULL_VERSION) NET_TFM=$(NET_TFM) DOTNET_MAJOR=$(DOTNET_MAJOR) \
	ECUFlasher_TargetDir="$(RELEASE_DIR)/" \
	Ecuflash_TargetDir="ecuflash/bin/Release/" \
	powershell.exe -NoProfile -ExecutionPolicy Bypass -File Installer/installer.ps1

# Framework-dependent publish folder (not single-file, not the MSI). Still needs the Desktop runtime matching NetTfm.
publish:
	@echo "Publishing to $(PUBLISH_DIR) ($(FULL_VERSION))..."
	@FULL_VERSION=$(FULL_VERSION) dotnet publish ECUFlasher/ECUFlasher.csproj --configuration Release --self-contained false -p:PublishSingleFile=false -o $(PUBLISH_DIR) --verbosity minimal
	@test -d "$(PUBLISH_DIR)/MemoryLayouts" || { echo "error: MemoryLayouts missing from $(PUBLISH_DIR)"; exit 1; }
	@ls "$(PUBLISH_DIR)/MemoryLayouts"/*.MemoryLayout.xml >/dev/null

# Self-contained single-file ecuflash for one RID. Writes publish/ecuflash-$(RID)/ and publish/ecuflash-$(FULL_VERSION)-$(RID).tar.gz.
ecuflash:
	@test -n "$(RID)" || { echo "error: set RID (linux-x64, linux-arm64, osx-x64, osx-arm64, win-x64, win-arm64)"; exit 1; }
	@echo "Publishing ecuflash $(RID) to $(ECUFLASH_PUBLISH_DIR) ($(FULL_VERSION))..."
	@rm -rf "$(ECUFLASH_PUBLISH_DIR)"
	@FULL_VERSION=$(FULL_VERSION) dotnet publish ecuflash/ecuflash.csproj \
		--configuration Release -r $(RID) --self-contained true \
		-p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
		-p:DebugType=None -p:DebugSymbols=false \
		-o $(ECUFLASH_PUBLISH_DIR) --verbosity minimal
	@test -f "$(ECUFLASH_PUBLISH_DIR)/$(ECUFLASH_BIN)" || { echo "error: $(ECUFLASH_BIN) missing from $(ECUFLASH_PUBLISH_DIR)"; exit 1; }
	@test -d "$(ECUFLASH_PUBLISH_DIR)/MemoryLayouts" || { echo "error: MemoryLayouts missing from $(ECUFLASH_PUBLISH_DIR)"; exit 1; }
	@ls "$(ECUFLASH_PUBLISH_DIR)/MemoryLayouts"/*.MemoryLayout.xml >/dev/null
	@tar -czf "$(ECUFLASH_TARBALL)" -C publish "ecuflash-$(RID)"
	@echo "Wrote $(ECUFLASH_TARBALL)"

run-avalonia:
	@echo "Building and running Avalonia companion ($(CONFIG))..."
	@FULL_VERSION=$(FULL_VERSION) dotnet run --project $(AVALONIA_PROJ) --configuration $(CONFIG) --no-launch-profile

clean:
	@echo "Cleaning build artifacts..."
	@find . -path ./vendor -prune -o -type d \( -name "bin" -o -name "obj" \) -exec rm -rf {} + 2>/dev/null || true
	@rm -rf publish
	@rm -f ecuflash-*-linux-*.tar.gz ecuflash-*-osx-*.tar.gz ecuflash-*-win-*.tar.gz

help:
	@echo "Available targets:"
	@echo "  make debug     - Build in Debug configuration (default)"
	@echo "  make release   - Build in Release configuration"
	@echo "  make test      - Build, compare resource images, and run unit tests"
	@echo "  make bench     - Live kwp info and dtc read on the first cable"
	@echo "  make publish   - Framework-dependent publish folder (not MSI)"
	@echo "  make ecuflash  - Self-contained ecuflash tar.gz (RID from uname on Linux, macOS, and Windows)"
	@echo "  make ecuflash RID=linux-x64 - Same, with an explicit RID"
	@echo "  make run-avalonia - Build and run the Avalonia companion UI"
	@echo "  make installer - Build the MSI installer"
	@echo "  make clean     - Remove all build artifacts"
	@echo "  make help      - Show this help message"
