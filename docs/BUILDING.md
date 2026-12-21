# Building NefMotoECUFlasher

This project builds with a Unix-style Makefile or with the Windows batch file.

## Unix-style Build (Recommended)

If you are using bash (Cygwin, MSYS, Git Bash, WSL, or any Unix system), use the Makefile:

```bash
# Build Debug (default)
make

# Build Release
make release

# Build Release and installer
make installer

# Framework-dependent publish folder (not the MSI; still needs .NET 10)
make publish

# Self-contained ecuflash tar.gz. RID comes from uname on Linux, MacOS, and Windows.
make ecuflash

# Or name one: linux-x64, linux-arm64, osx-x64, osx-arm64, win-x64, win-arm64
make ecuflash RID=linux-arm64

# Clean build artifacts
make clean
```

## Windows

```bat
REM Build Debug (default)
build.bat

REM Build Release
build.bat release

REM Build Release and installer
build.bat installer

REM Framework-dependent publish folder (not the MSI; still needs .NET 10)
build.bat publish
```

## Prerequisites

- **.NET 10 SDK** (preferred) or **Visual Studio** with MSBuild. End users of the MSI need the **.NET 10 Desktop Runtime**, not only the console runtime. The Unix `ecuflash` release archives are self-contained and do not need a separate runtime.
- Target framework is `NetTfm` in [`Directory.Build.props`](../Directory.Build.props) (`net10.0`). Shared libraries and tests use that TFM (no WPF). The WPF app is `$(NetTfm)-windows`. `EnableWindowsTargeting` lets non-Windows hosts restore the windows TFM. Output dirs do not include the TFM (`ECUFlasher/bin/msil/Debug` / `Release`).
- **WiX Toolset** (installer builds; MSI is **x64**, `-arch x64`). Version is [`.config/dotnet-tools.json`](../.config/dotnet-tools.json) (Dependabot can bump it). [`Installer/installer.ps1`](../Installer/installer.ps1) runs `dotnet tool restore` then `dotnet tool run wix`. There is no global `wix` on `PATH`. `make installer` and `build.bat installer` both invoke that script. UI and NetFx extensions are added at the json version during the installer build. `--acceptEula wix7` ([OSMF](https://wixtoolset.org/osmf/)) is hardcoded to match the WiX 7 pin. Change both in the same commit.

`make publish` / `build.bat publish` writes a framework-dependent copy to `publish/NefMotoECUFlasher`. It is not a substitute for the MSI: no shortcuts, no installer .NET check, and it still needs the .NET 10 Desktop runtime. `MemoryLayouts` is copied next to the executable. This is not a single-file exe.

`make ecuflash` writes a self-contained single-file `ecuflash` plus `MemoryLayouts/` to `publish/ecuflash-<rid>/` and packs `publish/ecuflash-<version>-<rid>.tar.gz`. On Linux, MacOS, and Windows the Makefile sets `RID` from `uname` (`linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64`, `win-x64`, `win-arm64`). Pass `RID=` to override, including a cross-publish. CI always passes `RID`. `build.yml` smokes `linux-x64` and `osx-arm64` on every push/PR. Release CI publishes all four Unix RIDs. [RELEASE.md](RELEASE.md)

## Resource images

The flasher uploads the checked-in `.bin` files under `Communication/Resources`.
The app `make` does not assemble them. The assembler is [`c167asm.py`](../Communication/Resources/c167asm.py).
To rebuild the images from source:

```bash
make -C Communication/Resources
```

`make test` compares each source with its `.bin`.

Sources and load addresses are in
[resource-sources.md](resource-sources.md).

## Fake update check

Set `NEFMOTO_FAKE_UPDATE=1` before starting the app. Every check reports a fake newer version and does not contact GitHub. The log records that the fake was active.

```powershell
$env:NEFMOTO_FAKE_UPDATE=1; & 'C:\Program Files\NefMotoECUFlasher\NefMotoECUFlasher.exe'
```
