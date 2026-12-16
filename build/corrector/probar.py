"""Checks a finished checker pack before it is published (V0.2 H6.3): its own Java starts it, the user's words and rules
work, the H6.2 sentences give what they gave then, and the other languages do not bring it down.

python probar.py <pack folder> <output folder>

Leaves the pack as it was. Exits with an error if anything is off.
"""
import pathlib, sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2] / "spikes" / "corrector"))
import ajuste, bench, recorte

HEAP_MB = 512
MIN_DETECTED = 25  # of 30 wrong sentences, as measured in H6.2
MAX_FALSE_ALERTS = 2  # of 70 right ones
LANGUAGES = {"español": "es", "español corto": "es", "mezcla": "es", "inglés correcto": "en", "inglés con error": "en", "portugués": "pt"}


def check(folder: pathlib.Path, output: pathlib.Path) -> list[str]:
    files = {folder / ajuste.SPELLING: ajuste.WORDS, folder / ajuste.GRAMMAR: ajuste.RULES}
    before = {path: path.read_bytes() if path.exists() else None for path in files}
    try:
        for path, text in files.items():
            path.write_text(text, encoding="utf-8")
        cases, auto, ready, memory = recorte.run(str(folder / "java" / "bin" / "java.exe"), folder, output, "paquete", HEAP_MB)
    finally:
        for path, data in before.items():
            path.unlink(missing_ok=True) if data is None else path.write_bytes(data)
    noisy = {ajuste.OWN_RULE, ajuste.NOISY_RULE}
    flagged = [case for case in cases if any(m["regla"] not in noisy for m in case["avisos"])]
    detected = sum(bool(case["esperado"]) for case in flagged)
    false_alerts = len(flagged) - detected
    own = sum(any(m["regla"] == ajuste.OWN_RULE for m in case["avisos"]) for case in cases)
    print(f"arranque {ready} ms, memoria {memory}, detectados {detected}/30, avisos falsos {false_alerts}/70, regla propia {own} frases")
    print(auto)
    problems = [f"{title}: {auto[title]}" for title, code in LANGUAGES.items() if not auto[title].startswith(code)]
    if detected < MIN_DETECTED:
        problems.append(f"solo detecta {detected}")
    if false_alerts > MAX_FALSE_ALERTS:
        problems.append(f"{false_alerts} avisos falsos")
    if own == 0:
        problems.append("la regla propia no funciona")
    return problems


def main() -> None:
    output = pathlib.Path(sys.argv[2])
    output.mkdir(parents=True, exist_ok=True)
    if problems := check(pathlib.Path(sys.argv[1]), output):
        raise SystemExit("El paquete no sirve: " + "; ".join(problems))


if __name__ == "__main__":
    main()
