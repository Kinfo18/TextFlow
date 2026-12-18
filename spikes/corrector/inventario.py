"""V0.2 H6.3: how much of the rule inventory the checker covers, section by section.

python inventario.py <java.exe> <LanguageTool folder> <output folder> [--exam] [--enable RULE,RULE] [--port N]

Reads inventario.tsv, the sentences the rules were written with. --exam reads inventario_examen.tsv instead and prints
only figures: never tune a rule with that file. Replaces grammar_custom.xml while it runs and restores it at the end, so use a copy of the pack.
"""
import argparse, collections, csv, json, pathlib, re, sys, urllib.parse, urllib.request
import xml.etree.ElementTree as ET

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import ajuste, bench, puntuacion


def check(text: str, enable: str) -> list[dict]:
    options = {"language": "es", "text": text} | ({"enabledRules": enable} if enable else {})
    data = urllib.parse.urlencode(options).encode()
    with urllib.request.urlopen(f"http://127.0.0.1:{bench.PORT}/v2/check", data, timeout=120) as reply:
        return [bench.describe(text, match) for match in json.load(reply)["matches"]]


def is_fixed(case: dict, matches: list[dict]) -> bool:
    """Some suggestion gives the expected sentence, alone or with the first suggestions of the other alerts."""
    matches = [m | {"sugerencias": [re.sub(r"[\u00a0\u202f]", " ", s) for s in m["sugerencias"]]} for m in matches]
    text, answers = case["texto"], case["esperado"].split(" || ")
    if any(ajuste.replace(text, m, s) in answers for m in matches for s in m["sugerencias"]):
        return True
    whole = text
    for match in sorted(matches, key=lambda m: -m["desde"]):
        if match["sugerencias"]:
            whole = ajuste.replace(whole, match, match["sugerencias"][0])
    return whole in answers


def report(cases: list[dict], enable: str, details: bool) -> None:
    score = collections.defaultdict(lambda: [0, 0, 0])
    for case in cases:
        matches = check(case["texto"], enable)
        fixed = bool(case["esperado"]) and is_fixed(case, matches)
        row = score[case["tipo"]]
        row[0] += 1
        row[1] += bool(matches)
        row[2] += fixed
        if details and (bool(matches) if not case["esperado"] else not fixed):
            found = [(m["regla"], m["texto"], m["sugerencias"][:3]) for m in matches]
            print("FALSO " if not case["esperado"] else "PARCIAL" if matches else "NADA  ", "|", case["texto"], "|", found)
    print("\nsección: frases, con aviso, corregidas")
    for kind, row in score.items():
        print(f"  {kind}: {row[0]}, {row[1]}, {row[2]}")
    wrong = [row for kind, row in score.items() if kind != "bien"]
    print("  errores en total:", *(sum(row[i] for row in wrong) for i in range(3)))


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("java")
    parser.add_argument("folder", type=pathlib.Path)
    parser.add_argument("output", type=pathlib.Path)
    parser.add_argument("--exam", action="store_true")
    parser.add_argument("--enable", default="")
    parser.add_argument("--port", type=int, default=bench.PORT)
    args = parser.parse_args()
    bench.PORT = args.port
    args.output.mkdir(parents=True, exist_ok=True)
    name = "inventario_examen.tsv" if args.exam else "inventario.tsv"
    with open(bench.HERE / name, encoding="utf-8", newline="") as file:
        cases = list(csv.DictReader(file, delimiter="\t", quoting=csv.QUOTE_NONE))
    grammar = args.folder / ajuste.GRAMMAR
    before = grammar.read_bytes() if grammar.exists() else None
    rules = "".join(ET.tostring(ET.parse(path).getroot(), encoding="unicode") for path in puntuacion.RULES)
    try:
        grammar.write_text(f'<?xml version="1.0" encoding="UTF-8"?>\n<rules lang="es">{rules}</rules>', encoding="utf-8")
        with open(args.output / f"inventario-{args.port}.log", "w", encoding="utf-8") as log:
            server, _ = bench.start(args.java, args.folder, 512, log)
            try:
                report(cases, args.enable, details=not args.exam)
            finally:
                server.kill()
                server.wait()
    finally:
        grammar.unlink(missing_ok=True) if before is None else grammar.write_bytes(before)


if __name__ == "__main__":
    main()
