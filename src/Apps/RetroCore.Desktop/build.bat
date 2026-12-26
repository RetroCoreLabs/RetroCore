@echo off
REM ===========================================================================
REM  Builds a Release, self-contained, single-file RetroCore.exe for Windows.
REM
REM  Output: .\publish\retrocore.exe  (one file, no .NET install required on the
REM  target machine). The native portaudio.dll is bundled into the exe and
REM  self-extracted at startup; if audio ever fails to load, the app still runs
REM  and degrades to silence with a status-bar note.
REM
REM  NoWarn=IL3000: the machine catalogue probes Assembly.Location for an OPTIONAL
REM  on-disk "Machines" plugin folder next to the exe. That returns empty in a
REM  single-file app and the probe is simply skipped; the built-in (statically
REM  referenced) machines are discovered by type scanning and still load. The
REM  IL3000 single-file analyzer warning is therefore safe to suppress here.
REM
REM  Usage:   build.bat            (defaults to win-x64)
REM           build.bat win-arm64  (override the runtime identifier)
REM           build.bat win-x64 path	o\media-catalogue-pack.zip
REM                                (also ship a prebuilt media catalogue pack)
REM
REM  The media catalogue pack is the site indexes a new user's first search is
REM  answered from. It is NOT built here: building it walks every web archive the
REM  catalogue knows, needs the network and takes a long time. Build it first with
REM  src\tools\MediaPackBuilder (media-pack-builder.exe), then pass its zip as the
REM  second argument. It is copied beside retrocore.exe, which is where the program
REM  looks for it (MediaCataloguePack.DefaultPackPath). Without it the program still
REM  works; the first search for each machine builds its index from the web.
REM ===========================================================================
setlocal

set "SCRIPT_DIR=%~dp0"
set "PROJECT=%SCRIPT_DIR%RetroCore.Desktop.csproj"
REM Not called OUTDIR: MSBuild reads every environment variable as a property, with no
REM regard to case, and OutDir is its own build-output folder. An OUTDIR variable made
REM every project build straight into publish, so the single-file exe landed beside
REM 500-odd loose DLLs, deps.json and runtimeconfig.json files.
set "PUBLISH_DIR=%SCRIPT_DIR%publish"

REM Runtime identifier — first argument overrides the default.
set "RID=%~1"
if "%RID%"=="" set "RID=win-x64"

REM The optional prebuilt media catalogue pack, second argument.
set "CATALOGUE_PACK=%~2"
if not "%CATALOGUE_PACK%"=="" if not exist "%CATALOGUE_PACK%" (
  echo *** Media catalogue pack not found: %CATALOGUE_PACK% ***
  exit /b 1
)

echo.
echo Publishing RetroCore  (Release, self-contained, single-file, %RID%)
echo Project: %PROJECT%
echo Output : %PUBLISH_DIR%
echo.

REM Clean the output dir so stale loose DLLs from a previous run never linger next to
REM the single-file exe (publish does not clean the folder on its own).
if exist "%PUBLISH_DIR%" rmdir /s /q "%PUBLISH_DIR%"

REM NOTE: IL3000 (single-file Assembly.Location probe) is suppressed in the project
REM file itself (RetroCore.Desktop.csproj NoWarn), NOT here. Passing
REM -p:NoWarn=... on the command line sets it as a GLOBAL MSBuild property, which
REM OVERRIDES every project's own <NoWarn> (even the $(NoWarn);... form) and so
REM un-suppressed legitimate per-project waivers (e.g. the MC68K generator's RS2008).
REM That clobbering is exactly what surfaced ~3000 phantom warnings, so it is gone.
REM -nodeReuse:false: otherwise every run leaves about 20 idle MSBuild worker processes
REM behind, which hold DLLs open so a later build can quietly keep an old binary.
dotnet publish "%PROJECT%" -c Release -r %RID% --self-contained true ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true ^
  -p:DebugType=none ^
  -p:DebugSymbols=false ^
  -p:TreatWarningsAsErrors=false ^
  -nodeReuse:false ^
  -o "%PUBLISH_DIR%"

if errorlevel 1 (
  echo.
  echo *** BUILD FAILED ***
  exit /b 1
)

if "%CATALOGUE_PACK%"=="" (
  echo.
  echo No media catalogue pack given; the program builds each index on first search.
) else (
  copy /y "%CATALOGUE_PACK%" "%PUBLISH_DIR%\media-catalogue-pack.zip" >nul
  if errorlevel 1 (
    echo *** Could not copy the media catalogue pack ***
    exit /b 1
  )
  echo.
  echo Media catalogue pack: %PUBLISH_DIR%\media-catalogue-pack.zip
)

echo.
echo Done. Single-file executable:
echo     %PUBLISH_DIR%\retrocore.exe
echo.
endlocal
