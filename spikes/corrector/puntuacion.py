"""V0.2 H6.3: what TextFlow's own rules fix and how often they are wrong.

python puntuacion.py <java.exe> <LanguageTool folder> <output folder>

Measures puntuacion.tsv, gramatica.tsv and preguntas.tsv and, for false alerts, every correct example sentence inside LanguageTool's own Spanish grammar.
Replaces grammar_custom.xml while it runs and restores it at the end.
"""
import csv, json, pathlib, re, sys, urllib.parse, urllib.request
import xml.etree.ElementTree as ET

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import ajuste, bench

CHECKER = bench.HERE.parents[1] / "src" / "TextFlow.Core" / "Checker"
RULES = [CHECKER / f"{name}Rules.xml" for name in (
    "Punctuation", "Grammar", "Question", "Agreement", "Verb", "Construction", "Confusion", "Symbol")]
CATEGORY = ",".join(ET.parse(path).getroot().get("id") for path in RULES)
MAX_FLAGGED_EXAMPLES = 15


def check(text: str, only_ours: bool) -> list[dict]:
    options = {"language": "es", "text": text} | ({"enabledOnly": "true", "enabledCategories": CATEGORY} if only_ours else {})
    data = urllib.parse.urlencode(options).encode()
    with urllib.request.urlopen(f"http://127.0.0.1:{bench.PORT}/v2/check", data, timeout=120) as reply:
        return [bench.describe(text, match) for match in json.load(reply)["matches"]]


def correct_examples(folder: pathlib.Path) -> list[str]:
    """Examples without a correction, whole sentences only."""
    source = (folder / "org/languagetool/rules/es/grammar.xml").read_text(encoding="utf-8")
    found = re.findall(r"<example>(.*?)</example>", source, flags=re.S)
    clean = (re.sub(r"\s+", " ", re.sub(r"<[^>]+>|&\w+;", "", text)).strip() for text in found)
    return list(dict.fromkeys(text for text in clean if len(text) > 15 and text[-1] in ".!?"))


def main() -> None:
    java, folder, output = sys.argv[1], pathlib.Path(sys.argv[2]), pathlib.Path(sys.argv[3])
    output.mkdir(parents=True, exist_ok=True)
    grammar = folder / ajuste.GRAMMAR
    before = grammar.read_bytes() if grammar.exists() else None
    category = "".join(ET.tostring(ET.parse(path).getroot(), encoding="unicode") for path in RULES)
    try:
        grammar.write_text(f'<?xml version="1.0" encoding="UTF-8"?>\n<rules lang="es">{category}</rules>', encoding="utf-8")
        with open(output / "puntuacion.log", "w", encoding="utf-8") as log:
            server, _ = bench.start(java, folder, 512, log)
            try:
                measure(folder)
            finally:
                server.kill()
                server.wait()
    finally:
        grammar.unlink(missing_ok=True) if before is None else grammar.write_bytes(before)


def measure(folder: pathlib.Path) -> None:
    cases = []
    for name in ("puntuacion.tsv", "gramatica.tsv", "preguntas.tsv"):
        with open(bench.HERE / name, encoding="utf-8", newline="") as file:
            cases += csv.DictReader(file, delimiter="\t", quoting=csv.QUOTE_NONE)
    cases += [case for case in bench.load_cases() if not case["esperado"]]
    fixed = total = false_alerts = 0
    for case in cases:
        text = case["texto"]
        matches = check(text, only_ours=False)
        if case["esperado"]:
            total += 1
            offered = {text[:m["desde"]] + s + text[m["desde"] + m["largo"]:] for m in matches for s in m["sugerencias"]}
            if case["esperado"] in offered:
                fixed += 1
            else:
                print("no arregla:", text, [(m["regla"], m["texto"], m["sugerencias"]) for m in matches])
        elif ours := [m for m in matches if m["regla"].startswith("TF_")]:
            false_alerts += 1
            print("aviso falso:", text, [(m["regla"], m["sugerencias"]) for m in ours])
    print(f"arregla {fixed}/{total}; avisos falsos {false_alerts}/{len(cases) - total}")
    examples = correct_examples(folder)
    flagged = [(text, m) for text in examples for m in check(text, only_ours=True)]
    for text, match in flagged:
        print(f"  {match['regla']}: {text} -> {match['sugerencias']}")
    print(f"ejemplos correctos de LanguageTool con aviso nuestro: {len(flagged)}/{len(examples)}")
    if fixed < total or len(flagged) > MAX_FLAGGED_EXAMPLES:
        raise SystemExit("Las reglas de puntuación no funcionan como se midió.")


if __name__ == "__main__":
    main()
