"""Copies LanguageTool without the languages the checker does not need (V0.2 H6.3, spikes/corrector/README.md).

python recortar.py <LanguageTool folder> <target folder that does not exist yet>
"""
import pathlib, shutil, sys

KEEP = ["es", "en", "ca", "pt"]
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


if __name__ == "__main__":
    trim(pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]), KEEP)
