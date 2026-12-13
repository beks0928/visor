#!/bin/bash
# Постоянная подпись Visor без аккаунта Apple Developer: свой сертификат «Visor Release».
#
# Зачем. С подписью ad-hoc каждая сборка для macOS новое приложение: после каждого обновления слетают разрешения
# (Календари, Автоматизация). Со своим сертификатом «личность» приложения одна и та же во всех версиях, и macOS их помнит.
# Связку ключей это не лечит: без Team ID (его даёт только сертификат Apple) она запоминает каждую сборку по хешу
# и после обновления спрашивает пароль снова.
# Gatekeeper такому сертификату не доверяет: образ из браузера по-прежнему открывается с предупреждением,
# это лечит только Developer ID и нотаризация.
#
# Что создаётся (всё вне репозитория, ключ никуда не отправляется):
#   ~/Library/Keychains/visor-signing.keychain-db   отдельная связка ключей с сертификатом и закрытым ключом
#   ~/.config/visor-signing/keychain-password       случайный пароль этой связки, доступ только владельцу
# Сохраните копии обоих файлов в надёжном месте: без них следующая версия получит новый сертификат,
# и у всех, кто обновится, снова слетят разрешения.
#
# Запуск один раз: scripts/signing-setup.sh. Повторный запуск ничего не меняет и печатает отпечаток сертификата.
set -euo pipefail

NAME="Visor Release"
DIR="$HOME/.config/visor-signing"
KEYCHAIN="$HOME/Library/Keychains/visor-signing.keychain-db"
PASS_FILE="$DIR/keychain-password"

fingerprint() {
    security find-certificate -c "$NAME" -Z "$KEYCHAIN" | sed -n 's/^SHA-1 hash: //p' | head -1
}

if [ -f "$KEYCHAIN" ] && [ -f "$PASS_FILE" ]; then
    security unlock-keychain -p "$(cat "$PASS_FILE")" "$KEYCHAIN"
    if security find-identity -p codesigning "$KEYCHAIN" | grep -q "\"$NAME\""; then
        echo "==> Сертификат «$NAME» уже есть. Отпечаток SHA-1: $(fingerprint)"
        exit 0
    fi
fi
if [ -f "$KEYCHAIN" ]; then
    echo "Связка $KEYCHAIN уже есть, но сертификата «$NAME» или пароля к ней нет. Разберитесь с ней вручную: скрипт её не трогает."
    exit 1
fi

umask 077
mkdir -p "$DIR"
TMP=$(mktemp -d)
trap 'rm -rf "$TMP"' EXIT

openssl rand -hex 24 | tr -d '\n' > "$PASS_FILE"
PASS=$(cat "$PASS_FILE")
P12_PASS=$(openssl rand -hex 16)

cat > "$TMP/cert.conf" <<CONF
[req]
distinguished_name = dn
x509_extensions = ext
prompt = no
[dn]
CN = $NAME
[ext]
basicConstraints = critical,CA:false
keyUsage = critical,digitalSignature
extendedKeyUsage = critical,codeSigning
CONF

# 25 лет: подпись без отметки времени действительна, пока действителен сертификат.
openssl req -x509 -newkey rsa:2048 -nodes -days 9125 -config "$TMP/cert.conf" \
    -keyout "$TMP/key.pem" -out "$TMP/cert.pem" 2>/dev/null
openssl pkcs12 -export -inkey "$TMP/key.pem" -in "$TMP/cert.pem" -name "$NAME" \
    -out "$TMP/identity.p12" -passout "pass:$P12_PASS"

security create-keychain -p "$PASS" "$KEYCHAIN"
# Без автоблокировки: сборка релиза не должна упираться в запертую связку.
security set-keychain-settings "$KEYCHAIN"
security unlock-keychain -p "$PASS" "$KEYCHAIN"
security import "$TMP/identity.p12" -k "$KEYCHAIN" -P "$P12_PASS" -T /usr/bin/codesign >/dev/null
# Разрешает codesign пользоваться ключом без окна с вопросом.
security set-key-partition-list -S apple-tool:,apple: -s -k "$PASS" "$KEYCHAIN" >/dev/null

echo "==> Создан сертификат «$NAME». Отпечаток SHA-1: $(fingerprint)"
echo "    Связка: $KEYCHAIN"
echo "    Пароль связки: $PASS_FILE"
echo "    Сохраните копии этих двух файлов в надёжном месте."
