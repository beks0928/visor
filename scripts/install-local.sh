#!/bin/bash
# Ставит Visor в «Программы» для себя: Release со своей подписью, без нотаризации.
# Собранное на этом же Mac приложение запускается без предупреждений Gatekeeper.
# Запущенный Visor закрывается и открывается заново из «Программ».
set -euo pipefail
cd "$(dirname "$0")/.."

# Подпись для себя. Если есть свой постоянный сертификат «Visor Release» (scripts/signing-setup.sh), подписываем им,
# как и релизы: «личность» приложения одна и та же при каждой пересборке и совпадает с версией из релиза, macOS не
# спрашивает заново пароль к связке ключей и разрешения (Автоматизация, Календари). Иначе берётся сертификат
# Apple Development, а без него остаётся ad-hoc: каждая сборка для macOS новое приложение, и все запросы повторяются.
IDENTITY="${VISOR_SIGN_IDENTITY:-}"
if [ -z "$IDENTITY" ] && [ -f "$HOME/Library/Keychains/visor-signing.keychain-db" ] && [ -f "$HOME/.config/visor-signing/keychain-password" ]; then
    IDENTITY="self"
fi
if [ -z "$IDENTITY" ]; then
    IDENTITY=$(security find-identity -v -p codesigning | sed -n 's/.*"\(Apple Development: [^"]*\)".*/\1/p' | head -1)
fi
IDENTITY="${IDENTITY:--}"
if [ "$IDENTITY" != "-" ]; then
    export VISOR_LOCAL=1
    echo "==> Подпись: $IDENTITY"
else
    echo "==> Подпись ad-hoc: при каждой установке macOS спросит пароль к связке ключей заново"
fi
VISOR_SIGN_IDENTITY="$IDENTITY" scripts/release.sh

DEST="/Applications/Visor.app"
pkill -x Visor 2>/dev/null || true
sleep 1
rm -rf "$DEST"
ditto build/local/Visor.app "$DEST"
# macOS ищет Visor по идентификатору и может запустить при входе копию из папки сборки, а не из «Программ».
# Убираем из реестра все копии в build/, остаётся только установленная.
LSREGISTER=/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister
find build -maxdepth 6 -name "Visor.app" -type d 2>/dev/null | while read -r copy; do "$LSREGISTER" -u "$copy" 2>/dev/null || true; done
"$LSREGISTER" -f "$DEST" 2>/dev/null || true
open "$DEST"
echo "==> Visor установлен в $DEST и запущен"
