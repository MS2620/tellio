#!/usr/bin/env python3
"""
Converts Resources/Localizable.xcstrings into per-language JSON dictionaries
for Tellio Windows (windows/src/Tellio.App/Assets/Locales/*.json),
converting Swift string format placeholders (%@, %lld, %1$@) to .NET ({0}, {1})
and merging optional Windows-specific overrides.
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

LANGUAGES = ["en", "es", "de", "fr", "pt-PT", "pl"]

# Matches Swift format specifiers such as %@, %1$@, %lld, %2$lld, %d, %.1f
FMT_RE = re.compile(r"%(?:(\d+)\$)?(?:ll|l)?[@duf]|%(?:(\d+)\$)?\.\d+f")


def swift_to_dotnet_format(text: str) -> str:
    """Convert Swift format specifiers into .NET positional format placeholders."""
    seq = 0

    def repl(match: re.Match[str]) -> str:
        nonlocal seq
        pos = match.group(1) or match.group(2)
        if pos is not None:
            idx = int(pos) - 1
        else:
            idx = seq
            seq += 1
        return f"{{{idx}}}"

    return FMT_RE.sub(repl, text)


def build_catalog(repo_root: Path) -> dict[str, dict[str, str]]:
    xcstrings_path = repo_root / "Resources" / "Localizable.xcstrings"
    data = json.loads(xcstrings_path.read_text(encoding="utf-8"))
    strings: dict = data.get("strings", {})

    overrides_path = repo_root / "windows" / "scripts" / "windows-localization-overrides.json"
    overrides: dict[str, dict[str, str]] = {}
    if overrides_path.exists():
        overrides = json.loads(overrides_path.read_text(encoding="utf-8"))

    out: dict[str, dict[str, str]] = {lang: {} for lang in LANGUAGES}

    for key, entry in strings.items():
        if not isinstance(entry, dict):
            continue
        locs = entry.get("localizations", {})
        en_val = locs.get("en", {}).get("stringUnit", {}).get("value", key)
        en_dotnet = swift_to_dotnet_format(en_val)
        out["en"][key] = en_dotnet

        for lang in LANGUAGES:
            if lang == "en":
                continue
            val = locs.get(lang, {}).get("stringUnit", {}).get("value")
            if val is not None:
                out[lang][key] = swift_to_dotnet_format(val)
            else:
                out[lang][key] = en_dotnet

    for lang, lang_overrides in overrides.items():
        if lang in out and isinstance(lang_overrides, dict):
            for k, v in lang_overrides.items():
                out[lang][k] = v

    return out


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--verify", action="store_true", help="Verify generated files match Localizable.xcstrings")
    args = parser.parse_args()

    repo_root = Path(__file__).resolve().parents[2]
    locales_dir = repo_root / "windows" / "src" / "Tellio.App" / "Assets" / "Locales"
    catalog = build_catalog(repo_root)

    if args.verify:
        mismatches = []
        for lang, mapping in catalog.items():
            target = locales_dir / f"{lang}.json"
            expected = json.dumps(mapping, ensure_ascii=False, indent=2, sort_keys=True) + "\n"
            if not target.exists() or target.read_text(encoding="utf-8") != expected:
                mismatches.append(str(target))
        if mismatches:
            print("Localization files out of date:", ", ".join(mismatches), file=sys.stderr)
            return 1
        print(f"Verified {len(catalog)} locale catalogs ({len(catalog['en'])} keys each).")
        return 0

    locales_dir.mkdir(parents=True, exist_ok=True)
    for lang, mapping in catalog.items():
        target = locales_dir / f"{lang}.json"
        target.write_text(json.dumps(mapping, ensure_ascii=False, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print(f"Generated {len(catalog)} locale catalogs ({len(catalog['en'])} keys each) in {locales_dir}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
