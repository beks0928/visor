#!/usr/bin/env python3
"""Строки интерфейса в Sources/Localizable.xcstrings.

  python3 scripts/l10n.py add '{"Русская строка": "English text", ...}'
      добавляет строки: русское значение = ключ, английское = перевод.
  python3 scripts/l10n.py check
      ищет в коде String(localized: "…") без русского или английского значения в каталоге.

Русские значения пишутся явно: без них сборка не создаёт русскую таблицу строк, и русский интерфейс
показывает английские переводы.
"""
import collections, json, pathlib, re, sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
CATALOG = ROOT / "Sources" / "Localizable.xcstrings"


def load():
    return json.loads(CATALOG.read_text(), object_pairs_hook=collections.OrderedDict)


def save(data):
    CATALOG.write_text(json.dumps(data, ensure_ascii=False, indent=2, separators=(",", " : ")) + "\n")


def unit(value):
    return {"stringUnit": {"state": "translated", "value": value}}


def add(pairs):
    data = load()
    for key, english in pairs.items():
        entry = data["strings"].setdefault(key, collections.OrderedDict())
        locs = entry.setdefault("localizations", collections.OrderedDict())
        locs["ru"] = unit(key)
        locs["en"] = unit(english)
    save(data)
    print(f"добавлено строк: {len(pairs)}")


def check():
    strings = load()["strings"]
    used = set()
    pattern = re.compile(r'String\(localized:\s*"((?:[^"\\]|\\.)*)"')
    for path in (ROOT / "Sources").glob("*.swift"):
        for match in pattern.finditer(path.read_text()):
            used.add(match.group(1).encode().decode("unicode_escape") if "\\u" in match.group(1) else match.group(1).replace('\\"', '"'))
    # Строки со вставками (\(…)) лежат в каталоге под ключом с %@ и %lld: их сверяет сборка, здесь только простые.
    plain = {k for k in used if "\\(" not in k}
    missing = sorted(k for k in plain if not {"ru", "en"} <= set((strings.get(k) or {}).get("localizations", {})))
    for key in missing:
        print("нет перевода:", key)
    print(f"простых строк в коде: {len(plain)}, без перевода: {len(missing)}")
    return 1 if missing else 0


if __name__ == "__main__":
    if len(sys.argv) >= 3 and sys.argv[1] == "add":
        add(json.loads(sys.argv[2]))
    elif len(sys.argv) == 2 and sys.argv[1] == "check":
        sys.exit(check())
    else:
        print(__doc__)
        sys.exit(2)
