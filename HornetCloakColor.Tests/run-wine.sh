#!/usr/bin/env bash
# Ubuntu 26.04, amd64. Test the Windows Steam build without writing into Steam.
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
cd "$root"
game=$(realpath "${1:-../../../Games/SteamLibrary/steamapps/common/Hollow Knight Silksong}")
ssmp=$(realpath "${2:-../SSMP/bin/Release/netstandard2.1}")
nuget=${NUGET_PACKAGES:-$HOME/.nuget/packages}
test -f "$game/BepInEx/core/BepInEx.dll"
test -f "$ssmp/SSMP.dll"
dotnet build HornetCloakColor.csproj -c Release -p:SilksongPluginsFolder= -p:SkipThunderstorePack=true -p:SSMPDll="$ssmp/SSMP.dll"
out=$root/bin/Release/netstandard2.1
if [[ ${HCC_RECORDER:-0} == 1 ]]; then
    dotnet build HornetCloakColor.Tests/InGame -c Release -p:SilksongFolder="$game"
fi
# Keep Wine, Windows registry, test saves, config and logs in a private session directory.
work=$(mktemp -d /tmp/hcc-wine.XXXXXXXX)
echo "Wine test directory $work"
cd "$work"
apt-get download wine64 libwine wine-common libz-mingw-w64
for deb in *.deb; do dpkg-deb -x "$deb" .; done
mkdir -p usr/share/wine/wine
ln -s ../nls usr/share/wine/wine/nls
export LD_LIBRARY_PATH=$work/usr/lib/x86_64-linux-gnu
export PATH=$LD_LIBRARY_PATH/wine:$PATH
export WINEPREFIX=$work/prefix WINEDEBUG=-all WINEDLLOVERRIDES='winhttp=n,b;mscoree,mshtml='
mkdir -p "$WINEPREFIX/drive_c/windows/system32"
cp usr/x86_64-w64-mingw32/lib/zlib1.dll "$WINEPREFIX/drive_c/windows/system32/"
wine wineboot -u
mkdir -p game/BepInEx/plugins/{SSMP,HornetCloakColor}
cd game
cp "$game"/{*.exe,*.dll,doorstop_config.ini,steam_appid.txt} .
ln -s "$game"/{Hollow*Data,MonoBleedingEdge,D3D12} .
cp -r "$game/BepInEx/core" BepInEx/
plugins=BepInEx/plugins
if [[ ${HCC_RECORDER:-0} == 1 ]]; then
    cp "$root/HornetCloakColor.Tests/InGame/bin/Release/netstandard2.1/CloakRecorder.dll" "$plugins/"
fi
cp "$nuget"/monodetour/0.7.18/lib/netstandard2.0/*.dll "$plugins/"
cp "$nuget"/silksong.modmenu/1.0.0/lib/netstandard2.1/Silksong.ModMenu.dll "$plugins/"
cp "$nuget"/silksong.unityhelper/1.2.0/lib/netstandard2.1/UnityHelper.dll "$plugins/"
cp "$ssmp"/{SSMP,BouncyCastle.Cryptography}.dll "$plugins/SSMP/"
cp -r "$out"/{HornetCloakColor*.dll,CloakMasks} "$plugins/HornetCloakColor/"
cat > "$work/launch.sh" <<'LAUNCH'
#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"
export LD_LIBRARY_PATH=$PWD/usr/lib/x86_64-linux-gnu
export PATH=$LD_LIBRARY_PATH/wine:$PATH
export WINEPREFIX=$PWD/prefix WINEDEBUG=-all WINEDLLOVERRIDES='winhttp=n,b;mscoree,mshtml='
cd game
exec wine 'Hollow Knight Silksong.exe' -screen-fullscreen 0 -screen-width 960 -screen-height 540 -logFile Player.log
LAUNCH
chmod +x "$work/launch.sh"
exec "$work/launch.sh"
