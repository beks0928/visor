#!/usr/bin/env python3
"""Английский интерфейс Windows-версии.

Строки в коде русские. Английские берутся из каталога Mac-версии (Sources/Localizable.xcstrings) и из
windows/l10n/extra.en.json (строки, которых на Mac нет). Итог — windows/src/Visor.Core/Strings.en.json.

    python3 windows/scripts/l10n.py wrap      # обернуть собранные из частей русские строки в L.T(...)
    python3 windows/scripts/l10n.py missing   # строки без перевода (JSON для extra.en.json)
    python3 windows/scripts/l10n.py build     # собрать Strings.en.json
    python3 windows/scripts/l10n.py check     # код выхода 1, если у строки нет перевода
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / "windows" / "src"
CATALOG = ROOT / "Sources" / "Localizable.xcstrings"
EXTRA = ROOT / "windows" / "l10n" / "extra.en.json"
OUT = SRC / "Visor.Core" / "Strings.en.json"

# Файлы, где русские слова — словарь разбора (калькулятор, единицы), а не надписи.
# На Mac они тоже не переводятся: в английском интерфейсе меняются только обозначения единиц и запись чисел.
SKIP_FILES = {"MathEngine.cs", "UnitsEngine.cs", "L10n.cs", "Snapshot.cs"}
CYR = re.compile(r"[А-Яа-яЁё]")
# Файл с этой пометкой сам выбирает язык (ru ? «…» : «…»): в словарь идут только строки внутри L.T(…) и L.F(…).
MARKER = "l10n: язык выбирается в коде"


# ---------- Разбор C# ----------

class Token:
    def __init__(self, kind, start, end, parts, holes):
        self.kind = kind      # "str" или "interp"
        self.start = start
        self.end = end
        self.parts = parts    # текстовые куски (для interp: len(holes)+1)
        self.holes = holes    # выражения в {}

    @property
    def key(self):
        if self.kind == "str":
            return self.parts[0]
        out = self.parts[0]
        for i, _ in enumerate(self.holes):
            out += "{%d}" % i + self.parts[i + 1]
        return out


ESC = {"n": "\n", "t": "\t", "r": "\r", "0": "\0", "\\": "\\", '"': '"', "'": "'", "a": "\a", "b": "\b", "f": "\f", "v": "\v"}


def read_escape(src, i):
    c = src[i + 1]
    if c == "u":
        return chr(int(src[i + 2:i + 6], 16)), i + 6
    if c == "x":
        j = i + 2
        while j < len(src) and j < i + 6 and src[j] in "0123456789abcdefABCDEF":
            j += 1
        return chr(int(src[i + 2:j], 16)), j
    return ESC.get(c, c), i + 2


def skip_char(src, i):
    j = i + 1
    while j < len(src):
        if src[j] == "\\":
            j += 2
            continue
        if src[j] == "'":
            return j + 1
        j += 1
    return j


def skip_hole(src, i):
    """i указывает сразу после «{». Возвращает (выражение, индекс после «}»)."""
    depth = 0
    start = i
    while i < len(src):
        c = src[i]
        if c in "([{":
            depth += 1
        elif c in ")]":
            depth -= 1
        elif c == "}":
            if depth == 0:
                return src[start:i], i + 1
            depth -= 1
        elif c == '"' or (c in "$@" and i + 1 < len(src) and src[i + 1] in '"$@'):
            tok, i = lex_string(src, i)
            if tok is not None:
                NESTED.append(tok)
            continue
        elif c == "'":
            i = skip_char(src, i)
            continue
        i += 1
    raise ValueError("незакрытая вставка")


def lex_string(src, i):
    """Строка с позиции i ($, @ или кавычка). Возвращает (Token|None, конец). Сырые строки \"\"\" пропускаются."""
    start = i
    dollars = 0
    verbatim = False
    while src[i] in "$@":
        if src[i] == "$":
            dollars += 1
        else:
            verbatim = True
        i += 1
    if src.startswith('"""', i):
        q = 0
        while src[i + q] == '"':
            q += 1
        end = src.find('"' * q, i + q)
        return None, end + q
    i += 1  # открывающая кавычка
    parts, holes = [""], []
    while i < len(src):
        c = src[i]
        if verbatim and c == '"':
            if src.startswith('""', i):
                parts[-1] += '"'
                i += 2
                continue
            i += 1
            break
        if not verbatim and c == "\\":
            ch, i = read_escape(src, i)
            parts[-1] += ch
            continue
        if not verbatim and c == '"':
            i += 1
            break
        if dollars and c == "{":
            if src.startswith("{{", i):
                parts[-1] += "{"
                i += 2
                continue
            expr, i = skip_hole(src, i + 1)
            holes.append(expr)
            parts.append("")
            continue
        if dollars and c == "}" and src.startswith("}}", i):
            parts[-1] += "}"
            i += 2
            continue
        parts[-1] += c
        i += 1
    return Token("interp" if dollars else "str", start, i, parts, holes), i


NESTED = []


def tokens(src):
    """Все строки файла, в том числе вложенные во вставки {…} (они идут отдельными токенами)."""
    NESTED.clear()
    i = 0
    out = []
    while i < len(src):
        c = src[i]
        if src.startswith("//", i):
            i = src.find("\n", i)
            if i < 0:
                break
            continue
        if src.startswith("/*", i):
            i = src.find("*/", i) + 2
            continue
        if c == "'":
            i = skip_char(src, i)
            continue
        if c == '"' or (c in "$@" and i + 1 < len(src) and src[i + 1] in '"$@'):
            tok, i = lex_string(src, i)
            if tok is not None:
                out.append(tok)
            continue
        i += 1
    return sorted(out + NESTED, key=lambda t: t.start)


def source_files():
    for path in sorted(SRC.rglob("*.cs")):
        if "/bin/" in str(path) or "/obj/" in str(path) or path.name in SKIP_FILES:
            continue
        yield path


_MAC = None


def mac_keys():
    global _MAC
    if _MAC is None:
        _MAC = set(catalog())
    return _MAC


def display_tokens(path):
    text = path.read_text(encoding="utf-8")
    found = [t for t in tokens(text) if CYR.search("".join(t.parts))]
    if MARKER in text:
        # Помеченный файл: только явные L.T(…) и строки, которые на Mac — надписи.
        found = [t for t in found if already_wrapped(text, t) or t.key in mac_keys()]
    return text, found


def line_of(text, pos):
    return text.count("\n", 0, pos) + 1


# ---------- Обёртка в L.T ----------

NON_DISPLAY = re.compile(r"(Regex|Rx\.\w+\(|Match\(|IsMatch\(|StartsWith\(|EndsWith\(|Contains\(|==|!=|\bcase |Split\(|Replace\(|nameof\()\s*$")


def already_wrapped(text, tok):
    return text[max(0, tok.start - 12):tok.start].rstrip().endswith(("L.T(", "L.F(", "L.Exact("))


def wrap(dry=False):
    changed = 0
    for path in source_files():
        text, toks = display_tokens(path)
        if MARKER in text:
            continue
        edits = []
        for tok in toks:
            if tok.kind != "interp" or already_wrapped(text, tok):
                continue
            line_start = text.rfind("\n", 0, tok.start) + 1
            before = text[line_start:tok.start]
            if NON_DISPLAY.search(before) or before.strip().startswith(("const ", "[")):
                print(f"пропуск {path.relative_to(ROOT)}:{line_of(text, tok.start)}: …{before.strip()[-50:]}")
                continue
            edits.append(tok)
        if not edits:
            continue
        if "--verbose" in sys.argv:
            for tok in edits:
                line = text[text.rfind("\n", 0, tok.start) + 1:text.find("\n", tok.end)].strip()
                print(f"  {line_of(text, tok.start)}: {line[:150]}")
        for tok in reversed(edits):
            text = text[:tok.start] + "L.T(" + text[tok.start:tok.end] + ")" + text[tok.end:]
        changed += len(edits)
        if not dry:
            path.write_text(text, encoding="utf-8")
        print(f"{path.relative_to(ROOT)}: {len(edits)}")
    print(f"обёрнуто: {changed}")


def concat():
    """Русские строки, склеенные плюсом: их шаблоном не переведёшь, надо переписать вставкой."""
    for path in source_files():
        text, toks = display_tokens(path)
        for tok in toks:
            after = text[tok.end:tok.end + 3].strip()
            before = text[max(0, tok.start - 3):tok.start].strip()
            if after.startswith("+") or before.endswith("+"):
                line = text[text.rfind("\n", 0, tok.start) + 1:text.find("\n", tok.end)].strip()
                print(f"{path.relative_to(ROOT)}:{line_of(text, tok.start)}: {line[:140]}")


# ---------- Словарь ----------

SPEC = re.compile(r"%(?:(\d+)\$)?(?:[-+ 0#]*\d*(?:\.\d+)?)(lld|ld|d|@|f|s|i|u|lu|llu)|%%")


def convert(fmt):
    """«Вышла версия %@» → «Вышла версия {0}». Номерные %2$@ → {1}."""
    counter = [0]

    def repl(m):
        if m.group(0) == "%%":
            return "%"
        if m.group(1):
            return "{%d}" % (int(m.group(1)) - 1)
        n = counter[0]
        counter[0] += 1
        return "{%d}" % n
    return SPEC.sub(repl, fmt)


def catalog():
    data = json.loads(CATALOG.read_text(encoding="utf-8"))
    result = {}
    for key, entry in data.get("strings", {}).items():
        en = entry.get("localizations", {}).get("en", {})
        value = en.get("stringUnit", {}).get("value")
        if value is None:
            plural = en.get("variations", {}).get("plural", {})
            value = (plural.get("other") or plural.get("one") or {}).get("stringUnit", {}).get("value")
        if value is None:
            continue
        result[convert(key)] = convert(value)
    return result


def needed():
    keys = {}
    for path in source_files():
        text, toks = display_tokens(path)
        for tok in toks:
            key = tok.key
            if CYR.search(key):
                keys.setdefault(key, f"{path.relative_to(SRC)}:{line_of(text, tok.start)}")
    return keys


def load_extra():
    return json.loads(EXTRA.read_text(encoding="utf-8")) if EXTRA.exists() else {}


def build(write=True):
    mac = catalog()
    extra = load_extra()
    out, missing = {}, {}
    for key, where in sorted(needed().items()):
        if extra.get(key):
            out[key] = extra[key]
        elif key in mac:
            out[key] = mac[key]
        else:
            missing[key] = where
    # Свои строки и формы множественного числа, даже если код собирает их не одной строкой.
    for key, value in extra.items():
        if value:
            out.setdefault(key, value)
    if write:
        OUT.write_text(json.dumps(out, ensure_ascii=False, indent=0, sort_keys=True) + "\n", encoding="utf-8")
    return out, missing


def main():
    cmd = sys.argv[1] if len(sys.argv) > 1 else "check"
    if cmd == "wrap":
        wrap(dry="--dry" in sys.argv)
    elif cmd == "concat":
        concat()
    elif cmd == "missing":
        _, missing = build(write=False)
        print(json.dumps({k: "" for k in missing}, ensure_ascii=False, indent=1))
        print(f"без перевода: {len(missing)}", file=sys.stderr)
    elif cmd == "where":
        _, missing = build(write=False)
        for k, w in missing.items():
            print(f"{w}\t{k!r}")
    elif cmd == "build":
        out, missing = build()
        print(f"Strings.en.json: {len(out)} строк, без перевода: {len(missing)}")
        sys.exit(1 if missing else 0)
    elif cmd == "check":
        _, missing = build(write=False)
        for k, w in missing.items():
            print(f"нет перевода: {w}: {k!r}")
        sys.exit(1 if missing else 0)
    else:
        print(__doc__)
        sys.exit(2)


if __name__ == "__main__":
    main()
