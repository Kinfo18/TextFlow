"""V0.2 H6.2: does LanguageTool trimmed to a few languages behave like the whole package?

python recorte.py <java.exe> <LanguageTool folder> <output folder>

Never changes the original folder: writes trimmed copies to the output folder. For each one it reports size, memory, whether
every alert on the bench.py sentences is identical to the whole package, and what happens with language=auto, which is what
the browser extension sends.
"""
import json, pathlib, shutil, sys, urllib.error, urllib.parse, urllib.request, zipfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import bench

HEAPS_MB = (256, 512)
PROPERTIES = "META-INF/org/languagetool/language-module.properties"
CLASSES = "org.languagetool.language."
# Catalan and Portuguese cannot go: CommonWordsDetector asks for them and the server does not start without them.
LANGUAGES = {
    "ca": ["Catalan", "ValencianCatalan", "BalearicCatalan"],
    "pt": ["Portuguese", "PortugalPortuguese", "BrazilianPortuguese", "AngolaPortuguese", "MozambiquePortuguese"],
    "es": ["Spanish", "SpanishVoseo"],
    "en": ["English", "AmericanEnglish", "BritishEnglish", "AustralianEnglish", "CanadianEnglish", "NewZealandEnglish",
           "SouthAfricanEnglish"],
}
# Dictionaries and tools that belong to a single language.
LANGUAGE_JARS = {
    "dutch-pos-dict": "nl", "languagetool-ga-dicts": "ga", "catalan-pos-dict": "ca", "lucene-gosen-ipadic": "ja", "hanlp": "zh",
    "morfologik-ukrainian-lt": "uk", "portuguese-pos-dict": "pt", "morfologik-crh-lt": "crh", "german-pos-dict": "de",
    "french-pos-dict": "fr", "asturian-pos-dict": "ast", "morphology-el": "el", "jwordsplitter": "de",
    "english-pos-dict": "en", "opennlp-postag-models": "en", "opennlp-chunk-models": "en", "opennlp-tokenize-models": "en",
}
# What the extension may send besides the text; the exact list it uses was not captured.
AUTO = {"language": "auto", "preferredVariants": "en-US,de-DE,pt-BR,ca-ES", "preferredLanguages": "es,en"}
AUTO_TEXTS = {
    "español": "Hola, buenas tardes, el pedido esta confirmado y el rider llegará pronto a la dirección.",
    "español corto": "Gracias, reviso.",
    "mezcla": "Hago el deploy del dashboard, reviso el ticket y lo comento en el standup con el team.",
    "inglés correcto": "Hello, the customer confirmed the order and the driver will arrive at the address soon.",
    "inglés con error": "The customer have confirmed the order and the driver will arrive soon to the adress.",
    "portugués": "Olá, o cliente confirmou o pedido e o entregador vai chegar ao endereço em breve.",
}


def trim(source: pathlib.Path, target: pathlib.Path, keep: list[str]) -> None:
    """Copy the package without the data of the languages that are not in keep."""
    data = source / "org" / "languagetool"
    codes = {p.name for kind in ("resource", "rules") for p in (data / kind).iterdir() if p.is_dir()} - set(keep)

    def ignore(folder, names):
        folder = pathlib.Path(folder)
        if folder in (data / "resource", data / "rules"):
            return [n for n in names if n in codes]
        if folder == source / "libs":
            return [n for n in names if LANGUAGE_JARS.get(n.removesuffix(".jar"), keep[0]) not in keep]
        return []

    shutil.copytree(source, target, ignore=ignore)
    classes = "\n\n".join("languageClasses=" + ",".join(CLASSES + name for name in LANGUAGES[code]) for code in keep)
    (target / PROPERTIES).write_text(classes + "\n", encoding="utf-8")


def size_mb(folder: pathlib.Path, archive: pathlib.Path) -> tuple[int, int]:
    files = [p for p in folder.rglob("*") if p.is_file()]
    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as file:
        for path in files:
            file.write(path, path.relative_to(folder))
    return round(sum(p.stat().st_size for p in files) / 1e6), round(archive.stat().st_size / 1e6)


def check_auto(text: str) -> str:
    body = urllib.parse.urlencode({**AUTO, "text": text}).encode()
    try:
        with urllib.request.urlopen(f"http://127.0.0.1:{bench.PORT}/v2/check", body, timeout=60) as reply:
            answer = json.load(reply)
        return f"{answer['language']['code']}, {len(answer['matches'])} avisos"
    except urllib.error.HTTPError as error:
        return f"HTTP {error.code}: {error.read().decode(errors='replace')[:200]}"
    except OSError as error:
        return f"sin respuesta ({type(error).__name__}): ver el registro"


def run(java: str, folder: pathlib.Path, output: pathlib.Path, name: str, heap: int) -> tuple[list, dict, int, str]:
    with open(output / f"{name}-{heap}.log", "w", encoding="utf-8") as log:
        server, ready = bench.start(java, folder, heap, log)
        try:
            cases = bench.review(bench.load_cases())
            auto = {title: check_auto(text) for title, text in AUTO_TEXTS.items()}
            memory = f"{bench.process(server.pid)[0]:.0f} MB" if server.poll() is None else "el servidor se cerró"
            return cases, auto, round(ready), memory
        finally:
            server.kill()
            server.wait()


def main() -> None:
    java, source, output = sys.argv[1], pathlib.Path(sys.argv[2]), pathlib.Path(sys.argv[3])
    output.mkdir(parents=True, exist_ok=True)
    whole = None
    for name, keep in {"completo": None, "es-ca-pt": ["es", "ca", "pt"], "es-en-ca-pt": ["es", "en", "ca", "pt"]}.items():
        folder = source
        if keep:
            folder = output / name
            if folder.exists():
                raise SystemExit(f"{folder} already exists: use an empty output folder")
            trim(source, folder, keep)
        disk, packed = size_mb(folder, output / f"{name}.zip")
        print(f"== {name}: {disk} MB, zip {packed} MB")
        for heap in HEAPS_MB:
            cases, auto, ready, memory = run(java, folder, output, name, heap)
            whole = whole or cases
            different = [(a["texto"], a["avisos"], b["avisos"]) for a, b in zip(whole, cases, strict=True) if a != b]
            print(f"-- Xmx {heap}: arranque {ready} ms, memoria al final {memory}")
            print(f"avisos distintos del completo: {len(different)}/{len(cases)} {different or ''}")
            for title, result in auto.items():
                print(f"  auto, {title}: {result}", flush=True)


if __name__ == "__main__":
    main()
