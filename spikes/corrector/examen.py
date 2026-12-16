"""V0.2 H6.3: an exam with errors that were not used to tune anything, against a server that is already running.

python examen.py [port] [examen.tsv]   (8081 is TextFlow's own checker, with the user's rules)
"""
import collections, csv, pathlib, sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import bench


def main() -> None:
    bench.PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 8081
    path = pathlib.Path(sys.argv[2]) if len(sys.argv) > 2 else bench.HERE / "examen.tsv"
    with open(path, encoding="utf-8", newline="") as file:
        cases = list(csv.DictReader(file, delimiter="\t", quoting=csv.QUOTE_NONE))
    score = collections.defaultdict(lambda: [0, 0, 0])
    for case in cases:
        text = case["texto"]
        # The word chosen by the user's own rules is not what is being examined.
        alerts = [m for m in (bench.describe(text, m) for m in bench.check(text)[0]) if not m["regla"].startswith("TEXTFLOW_")]
        offered = {text[:m["desde"]] + s + text[m["desde"] + m["largo"]:] for m in alerts for s in m["sugerencias"]}
        fixed = any(answer in offered for answer in case["esperado"].split(" || "))
        row = score[case["tipo"]]
        row[0] += 1
        row[1] += bool(alerts)
        row[2] += fixed
        if not fixed:
            print("parcial " if alerts else "NO AVISA", "|", text, "|", [(m["regla"], m["texto"], m["sugerencias"][:4]) for m in alerts])
    print("\ntipo: frases, avisa, propone la corrección exacta")
    for kind, row in score.items():
        print(f"  {kind}: {row[0]}, {row[1]}, {row[2]}")
    print("  total:", *(sum(row[i] for row in score.values()) for i in range(3)))


if __name__ == "__main__":
    main()
