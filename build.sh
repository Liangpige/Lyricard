#!/bin/bash
# Build Lyricard (浮声) with the in-box .NET Framework C# compiler.
# NOTE: csc.exe receives argv as ANSI, so every argument must stay ASCII.
# That is why we cd into src/ and pass only relative paths for the project files.
#
#   bash build.sh            build + deploy to the install folder
#   bash build.sh dist       produce dist/Lyricard-v<version>.zip AND copy it to the Desktop
#   bash build.sh desktop    same as dist (kept for compatibility)
set -u

# Git-Bash on CI (and any MSYS shell) rewrites arguments that start with "/" into
# Windows paths, which turns "/nologo" into "C:/Program Files/Git/nologo". csc.exe
# wants the raw switch, so opt out of that conversion for everything below.
export MSYS2_ARG_CONV_EXCL="*"
export MSYS_NO_PATHCONV=1

PROJ="$(cd "$(dirname "$0")" && pwd)"   # MSYS path; PowerShell calls go through cygpath -w
CSC="C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
WPF="C:/Windows/Microsoft.NET/Framework64/v4.0.30319/WPF"
GAC="C:/Windows/Microsoft.NET/assembly/GAC_MSIL"
REF="C:/Program Files (x86)/Reference Assemblies/Microsoft/Framework/.NETFramework/v4.7.2"

APP="Lyricard"
VERSION="0.5.9"
# Where "bash build.sh" deploys. Leave empty (or set LYRICARD_INSTALL) to only build.
INSTALL="${LYRICARD_INSTALL:-}"

mkdir -p "$PROJ/bin"
rm -f "$PROJ/bin/$APP.exe" "$PROJ/bin/AppleMusicCard.exe"

cd "$PROJ/src" || exit 1

REFS=()
for d in \
  "$WPF/PresentationFramework.dll" \
  "$WPF/PresentationCore.dll" \
  "$WPF/WindowsBase.dll" \
  "$GAC/System.Xaml/v4.0_4.0.0.0__b77a5c561934e089/System.Xaml.dll" \
  "$GAC/System.Drawing/v4.0_4.0.0.0__b03f5f7f11d50a3a/System.Drawing.dll" \
  "$GAC/System.Windows.Forms/v4.0_4.0.0.0__b77a5c561934e089/System.Windows.Forms.dll" \
  "$REF/Facades/System.Runtime.dll" ; do
  if [ -f "$d" ]; then REFS+=("/r:$d"); else echo "MISSING REF: $d" >&2; fi
done

REFS+=("/r:../libs/pkg/ref/netstandard2.0/Windows.Foundation.UniversalApiContract.winmd")
REFS+=("/r:../libs/pkg/ref/netstandard2.0/Windows.Foundation.FoundationContract.winmd")

# Only suppress the four noise classes we actually cannot fix here:
#   1701/1702  assembly binding (WinRT facade refs always trip this)
#   1591       missing XML comment on public members
#   0618       obsolete API (WPF bits we deliberately still use on .NET 4.x)
# Unused locals/fields (0219/0414/0169) are deliberately NOT suppressed any more:
# they are how dead code announces itself, and the build now prints the count.
LOG=$(mktemp 2>/dev/null || echo /tmp/lyricard-csc.log)
"$CSC" \
  /nologo /noconfig /target:winexe /platform:x64 /optimize+ /debug- \
  /nowarn:1701,1702,1591,0618 \
  /out:../bin/$APP.exe \
  /win32manifest:app.manifest \
  /win32icon:../assets/lyricard.ico \
  "${REFS[@]}" \
  /r:System.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Xml.Linq.dll \
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll \
  Program.cs Config.cs ProgressBar.cs LyricRows.cs PresetSeed.cs CardConfig.cs Backdrop.cs LayoutEngine.cs ModuleRenderer.cs CardPreview.cs Players.cs AudioPeak.cs AudioSpectrum.cs Reactor.cs ReactorTargets.cs CoverSpectrum.cs MotionPage.cs AudioVoice.cs CoverArt.cs SystemVolume.cs FullscreenWatch.cs Json.cs Smtc.cs ZhScript.cs Lyrics.cs TtmlSource.cs KugouState.cs CdpBridge.cs PlayerLaunch.cs BuildStamp.cs PlaybackClock.cs NcmPlugins.cs CardWindow.cs CardWindow.Input.cs CardWindow.Look.cs CardWindow.Menu.cs CardWindow.Motion.cs CardWindow.Tick.cs Native.cs Tray.cs \
  TextMetrics.cs AmProbe.cs MenuTheme.cs UiTheme.cs UiKit.cs Net.cs NetEaseQueue.cs ColorLibraryWindow.cs FontLibraryWindow.cs Strings.cs SettingsWindow.cs MainWindow.cs LookPages.cs Uninstall.cs UserData.cs Shortcut.cs CandidateWindow.cs Updater.cs 2>&1 | tee "$LOG"
rc=${PIPESTATUS[0]}
WARN=$(grep -c "warning CS" "$LOG" 2>/dev/null || true)
[ -z "$WARN" ] && WARN=0
if [ "$WARN" -gt 0 ]; then
  echo
  echo "!! $WARN compiler warning(s) -- unused locals/fields are how dead code shows up."
fi
rm -f "$LOG"
echo "csc exit=$rc warnings=$WARN"
ls -l "$PROJ/bin/$APP.exe" 2>/dev/null

# Deploy to the install directory.
# Running the card from inside the DSH workspace gets it a restricted token that
# cannot enumerate processes, which breaks the "is Apple Music running" probe, so the
# live copy lives outside the workspace.
if [ $rc -eq 0 ] && [ -d "$INSTALL" ]; then
  powershell.exe -NoProfile -Command "Stop-Process -Name $APP,AppleMusicCard -Force -ErrorAction SilentlyContinue" >/dev/null 2>&1
  sleep 1
  mkdir -p "$INSTALL/data"
  cp -f "$PROJ/bin/$APP.exe" "$INSTALL/$APP.exe" && echo "deployed to $INSTALL/$APP.exe"
  rm -f "$INSTALL/AppleMusicCard.exe"   # old name after the rename
  [ -f "$INSTALL/data/config.ini" ] || cp -f "$PROJ/bin/data/config.ini" "$INSTALL/data/config.ini" 2>/dev/null
fi

# Optional: distributable zip (exe + INSTALL.md + README.md).
if [ "${1:-}" = "dist" ] || [ "${1:-}" = "desktop" ]; then
  if [ $rc -eq 0 ]; then
    NAME="$APP-v$VERSION"
    OUT="$PROJ/dist/$NAME"
    ZIP="$PROJ/dist/$NAME.zip"
    rm -rf "$OUT" "$ZIP" 2>/dev/null
    mkdir -p "$OUT"
    cp -f "$PROJ/bin/$APP.exe" "$OUT/"
    cp -f "$PROJ/README.md" "$OUT/"
    cp -f "$PROJ/INSTALL.md" "$OUT/"
    cp -f "$PROJ/LICENSE" "$OUT/"
    cp -f "$PROJ/packaging/Make shortcut.cmd" "$OUT/"
    # NOTE: no .lnk is shipped. A .lnk generated here would bake this machine's
    # absolute path into the release. The user gets one by double-clicking
    # "Make shortcut.cmd" (it calls `Lyricard.exe --shortcut desktop`).
    OUTW="$(cygpath -w "$OUT")"
    ZIPW="$(cygpath -w "$ZIP")"
    powershell.exe -NoProfile -Command "Compress-Archive -Path '$OUTW\\*' -DestinationPath '$ZIPW' -Force" 2>&1 | head -3
    ls -l "$ZIP"
    # The owner wants a fresh package on the Desktop every single time, and the
    # previous version's zip should not pile up next to it.
    powershell.exe -NoProfile -Command "\$d=[Environment]::GetFolderPath('Desktop'); \$t=Join-Path \$d '$NAME.zip'; Copy-Item -LiteralPath '$ZIPW' -Destination \$t -Force; Get-ChildItem -LiteralPath \$d -Filter 'Lyricard-v*.zip' -File | Where-Object { \$_.FullName -ne \$t } | Remove-Item -Force; if (Test-Path \$t) { Write-Output ('desktop: ' + \$t + ' (' + (Get-Item \$t).Length + ' bytes)') } else { Write-Output 'desktop copy FAILED' }"

  fi
fi
exit $rc
