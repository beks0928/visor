#!/bin/bash
# Сборка Visor для Windows к релизу на GitHub. Запускается на Mac, Linux или Windows (Git Bash), нужен .NET 10 SDK.
#
#   windows/scripts/release.sh
#
# Версия берётся из project.yml Mac-версии (MARKETING_VERSION): у обеих версий один номер и один релиз.
# Результат в build/release-windows: Visor-Windows-x64.zip, Visor-Windows-arm64.zip и SHA256SUMS-windows.
# Эти три файла прикладываются к тому же релизу, что Visor.zip и Visor.dmg: install.ps1 читает именно их.
set -euo pipefail
cd "$(dirname "$0")/../.."

DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
VERSION=$(grep -m1 'MARKETING_VERSION' project.yml | sed -E 's/.*"([0-9.]+)".*/\1/')
OUT="build/release-windows"
rm -rf "$OUT"
mkdir -p "$OUT"

echo "==> Перевод"
# Словарь собирается заново: у каждой русской строки интерфейса должен быть английский вариант.
python3 windows/scripts/l10n.py build

echo "==> Тесты"
"$DOTNET" test windows/tests/Visor.Core.Tests --nologo -v quiet

for RID in win-x64 win-arm64; do
    ARCH="${RID#win-}"
    echo "==> Сборка Visor $VERSION для Windows $ARCH"
    "$DOTNET" publish windows/src/Visor.App -c Release -r "$RID" --self-contained \
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None \
        -p:Version="$VERSION" -o "$OUT/$ARCH" --nologo -v quiet
    (cd "$OUT/$ARCH" && zip -q -9 "../Visor-Windows-$ARCH.zip" Visor.exe)
    rm -rf "${OUT:?}/$ARCH"
done

(cd "$OUT" && shasum -a 256 Visor-Windows-x64.zip Visor-Windows-arm64.zip > SHA256SUMS-windows)
echo "==> Готово: $OUT/Visor-Windows-x64.zip, $OUT/Visor-Windows-arm64.zip, $OUT/SHA256SUMS-windows"
