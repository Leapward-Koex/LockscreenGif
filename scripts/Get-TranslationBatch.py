"""Print contextual translation work for one catalog without using a translation service."""
import argparse
import hashlib
import json
from pathlib import Path
import sys
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1] / "LockScreenGif" / "Strings"

def main():
    languages = json.loads((ROOT / "languages.json").read_text(encoding="utf-8"))
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("language", choices=[entry["tag"] for entry in languages if entry["tag"] != "en-US"])
    parser.add_argument("--all", action="store_true", help="Include existing translations for a review")
    parser.add_argument("--offset", type=int, default=0, help="Skip this many matching English entries")
    parser.add_argument("--limit", type=int, default=32, help="Maximum English entries in this batch")
    args = parser.parse_args()
    if args.limit < 1 or args.offset < 0:
        parser.error("Use a positive limit and a non-negative offset.")
    tag = args.language
    language = next(entry for entry in languages if entry["tag"] == tag)
    glossary = json.loads((ROOT / "glossary.json").read_text(encoding="utf-8"))
    translations = ROOT / "Translations" / (tag + ".json")
    current = json.loads(translations.read_text(encoding="utf-8")) if translations.exists() else {}
    pending = []
    for item in ET.parse(ROOT / "en-us" / "Resources.resw").findall("data"):
        key, source, comment = item.attrib["name"], item.findtext("value"), item.findtext("comment")
        checksum = hashlib.sha256((source + "\n" + comment).encode("utf-8")).hexdigest()[:16]
        keys = [key]
        if key.endswith("_Other"):
            categories = {
                "slavic": ["Few", "Many"], "polish": ["Few", "Many"], "czech": ["Few"],
                "arabic": ["Zero", "Two", "Few", "Many"], "million": ["Many"], "zeroOneMillion": ["Many"],
            }
            keys.extend(key[:-5] + category for category in categories.get(language["plural"], []))
        required = [k for k in keys if args.all or current.get(k, {}).get("source") != checksum]
        if required:
            pending.append({"english": source, "context": comment, "source": checksum,
                            "translations": {k: current.get(k, {}).get("text") for k in required}})
    sys.stdout.reconfigure(encoding="utf-8")
    print(json.dumps({"language": tag, "guidance": glossary["guidance"],
                      "terms": dict(zip(glossary["terms"], glossary[tag], strict=True)),
                      "totalMatching": len(pending),
                      "entries": pending[args.offset:args.offset + args.limit]}, ensure_ascii=False, indent=2))

if __name__ == "__main__":
    main()
