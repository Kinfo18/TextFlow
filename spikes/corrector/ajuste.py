"""V0.2 H6.2: LanguageTool with the user's vocabulary and one rule of their own, and what automatic correction would do.

python ajuste.py <java.exe> <LanguageTool folder> <output folder>

Writes two custom files inside the LanguageTool folder and restores them at the end. Use a throwaway copy.
"""
import pathlib, sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import bench

HEAP_MB = 384
SPELLING = "org/languagetool/resource/es/hunspell/spelling_custom.txt"
GRAMMAR = "org/languagetool/rules/es/grammar_custom.xml"
WORDS = "OneView\nBackoffice\ndropoff\nstandup\n"
OWN_RULE = "TEXTFLOW_1"
RULES = f"""<?xml version="1.0" encoding="UTF-8"?>
<rules lang="es">
  <category id="TEXTFLOW" name="Mis reglas">
    <rule id="{OWN_RULE}" name="orden">
      <pattern><token>orden</token></pattern>
      <message>Mi regla: <suggestion>pedido</suggestion></message>
      <example correction="pedido">La <marker>orden</marker> llegó.</example>
    </rule>
  </category>
</rules>
"""
NOISY_RULE = "DIACRITICS_OTHERS"  # «Valida los datos» -> «Válida los datos»


def is_fixed(case, text):
    return text in case["esperado"].split(" || ")


def replace(text, match, suggestion):
    return text[:match["desde"]] + suggestion + text[match["desde"] + match["largo"]:]


def correct(case, without):
    """Apply every match with a single suggestion, from the end to the start."""
    text = case["texto"]
    for match in sorted(case["avisos"], key=lambda m: -m["desde"]):
        if match["total_sugerencias"] == 1 and not match["vocabulario"] and match["regla"] not in without:
            text = replace(text, match, match["sugerencias"][0])
    return text


def report(title, cases, without):
    wrong = [c for c in cases if c["esperado"]]
    right = [c for c in cases if not c["esperado"]]
    alerts = {id(c): [m for m in c["avisos"] if m["regla"] not in without] for c in cases}
    offered = sum(any(is_fixed(c, replace(c["texto"], m, s)) for m in alerts[id(c)] for s in m["sugerencias"]) for c in wrong)
    results = [(c, correct(c, without)) for c in wrong]
    changed = [(c["texto"], text) for c, text in results if text != c["texto"] and not is_fixed(c, text)]
    spoiled = [(c["texto"], correct(c, without)) for c in right if correct(c, without) != c["texto"]]
    print(f"== {title}")
    print(f"errores detectados {sum(bool(alerts[id(c)]) for c in wrong)}/{len(wrong)}, con la corrección entre las 5 primeras {offered}")
    print(f"correctas con aviso {sum(bool(alerts[id(c)]) for c in right)}/{len(right)}")
    print(f"automático: arregla {sum(is_fixed(c, t) for c, t in results)}, cambia mal {changed}, estropea {spoiled}")


def run(java, folder, output, name):
    with open(output / f"{name}.log", "w", encoding="utf-8") as log:
        server, _ = bench.start(java, folder, HEAP_MB, log)
        try:
            return bench.review(bench.load_cases())
        finally:
            server.kill()
            server.wait()


def main():
    java, folder, output = sys.argv[1], pathlib.Path(sys.argv[2]), pathlib.Path(sys.argv[3])
    output.mkdir(parents=True, exist_ok=True)
    report("de fábrica", run(java, folder, output, "fabrica"), set())
    files = {folder / SPELLING: WORDS, folder / GRAMMAR: RULES}
    before = {path: path.read_bytes() if path.exists() else None for path in files}
    try:
        for path, text in files.items():
            path.write_text(text, encoding="utf-8")
        cases = run(java, folder, output, "ajustado")
    finally:
        for path, data in before.items():
            path.unlink(missing_ok=True) if data is None else path.write_bytes(data)
    with_word = [c for c in cases if "orden" in c["texto"].lower().replace(".", " ").replace(",", " ").split()]
    print(f"regla propia: {sum(any(m['regla'] == OWN_RULE for m in c['avisos']) for c in with_word)}/{len(with_word)}")
    report("con vocabulario", cases, {OWN_RULE})
    report("con vocabulario y sin la regla ruidosa", cases, {OWN_RULE, NOISY_RULE})


if __name__ == "__main__":
    main()
