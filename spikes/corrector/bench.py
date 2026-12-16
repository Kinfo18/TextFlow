"""V0.2 H6.2: does a local LanguageTool meet the thresholds (docs/plugins-plan.md)?

python bench.py <java.exe> <LanguageTool folder> <output folder> [--heaps 256,512]

Starts the server on 127.0.0.1 only, once per heap size, and measures start, memory, idle CPU and latency. With the last
heap it also checks frases.tsv and the dictation corpus. Standard library only; no text leaves this PC.
"""
import argparse, csv, json, pathlib, statistics, subprocess, time, urllib.parse, urllib.request

HERE = pathlib.Path(__file__).resolve().parent
PORT = 18081
VOCABULARY = ["rider", "pickup", "dropoff", "stock", "standup", "dashboard", "ticket", "jira", "slack", "oneview", "backoffice"]
PARAGRAPH = (
    "Hola, buenas tardes, gracias por comunicarte con nosotros. Lamento mucho los inconvenientes con tu pedido. Voy a revisar "
    "el estado de la orden, dame un momento por favor. El rider indica que el local esta cerrado y que nadie responde. "
    "Te confirmo que el reembolso se verá reflejado en un plazo de cinco a siete días hábiles. {n} es el número del caso.")


def check(text):
    data = urllib.parse.urlencode({"language": "es", "text": text}).encode()
    started = time.perf_counter()
    with urllib.request.urlopen(f"http://127.0.0.1:{PORT}/v2/check", data, timeout=60) as reply:
        matches = json.load(reply)["matches"]
    return matches, (time.perf_counter() - started) * 1000


def process(pid):
    """Working set and private memory in MB, CPU seconds."""
    out = subprocess.run(
        ["powershell", "-NoProfile", "-Command",
         f"$p=Get-Process -Id {pid}; [string]::Format([cultureinfo]::InvariantCulture,'{{0}} {{1}} {{2}}',"
         "$p.WorkingSet64/1MB,$p.PrivateMemorySize64/1MB,$p.TotalProcessorTime.TotalSeconds)"],
        capture_output=True, text=True, check=True).stdout
    return [float(x) for x in out.split()]


def start(java, folder, heap, log):
    started = time.perf_counter()
    server = subprocess.Popen(
        [java, f"-Xmx{heap}m", "-XX:+UseSerialGC", "-cp", "languagetool-server.jar", "org.languagetool.server.HTTPServer",
         "--port", str(PORT)], cwd=folder, stdout=log, stderr=subprocess.STDOUT)
    while True:
        try:
            urllib.request.urlopen(f"http://127.0.0.1:{PORT}/v2/healthcheck", timeout=2).read()
            return server, (time.perf_counter() - started) * 1000
        except OSError:
            if server.poll() is not None or time.perf_counter() - started > 90:
                server.kill()
                raise SystemExit("the server did not start: see server.log")
            time.sleep(0.05)


def percentile(values, share):
    return sorted(values)[min(len(values) - 1, int(len(values) * share))]


def measure(pid, idle_seconds):
    at_start = process(pid)
    _, first = check("Hola, buenas tardes.")
    _, second = check("El rider llegó al local.")
    short = [check(f"El rider indica que el local {i} esta cerrado.")[1] for i in range(60)]
    long = [check(PARAGRAPH.format(n=1000 + i))[1] for i in range(40)]
    busy = process(pid)
    time.sleep(idle_seconds)
    idle = process(pid)
    return {
        "ram_arranque_mb": round(at_start[0]), "primera_ms": round(first), "segunda_ms": round(second),
        "frase_p50_ms": round(statistics.median(short)), "frase_p95_ms": round(percentile(short, 0.95)),
        "parrafo_p50_ms": round(statistics.median(long)), "parrafo_p95_ms": round(percentile(long, 0.95)),
        "ram_uso_mb": round(busy[0]), "privada_uso_mb": round(busy[1]), "ram_reposo_mb": round(idle[0]),
        "cpu_reposo_pct": round(100 * (idle[2] - busy[2]) / idle_seconds, 2),
    }


def touches_vocabulary(text, match):
    return any(word in text[match["offset"]:match["offset"] + match["length"]].lower() for word in VOCABULARY)


def describe(text, match):
    return {
        "regla": match["rule"]["id"], "categoria": match["rule"]["category"]["id"], "tipo": match["rule"]["issueType"],
        "desde": match["offset"], "largo": match["length"], "texto": text[match["offset"]:match["offset"] + match["length"]],
        "sugerencias": [r["value"] for r in match["replacements"][:5]], "total_sugerencias": len(match["replacements"]),
        "vocabulario": touches_vocabulary(text, match),
    }


def review(cases):
    for case in cases:
        case["avisos"] = [describe(case["texto"], m) for m in check(case["texto"])[0]]
    return cases


def load_cases():
    with open(HERE / "frases.tsv", encoding="utf-8", newline="") as file:
        cases = [dict(row) for row in csv.DictReader(file, delimiter="\t", quoting=csv.QUOTE_NONE)]
    with open(HERE.parent / "asr" / "corpus.tsv", encoding="utf-8", newline="") as file:
        phrases = dict.fromkeys(row["reference"] for row in csv.DictReader(file, delimiter="\t", quoting=csv.QUOTE_NONE))
    return cases + [{"tipo": "corpus", "texto": phrase, "esperado": ""} for phrase in phrases]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("java")
    parser.add_argument("folder")
    parser.add_argument("output", type=pathlib.Path)
    parser.add_argument("--heaps", default="256,384,512,768")
    parser.add_argument("--idle", type=int, default=45)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    heaps = [int(h) for h in args.heaps.split(",")]
    with open(args.output / "server.log", "w", encoding="utf-8") as log:
        for heap in heaps:
            server, ready = start(args.java, args.folder, heap, log)
            try:
                print(json.dumps({"xmx_mb": heap, "arranque_ms": round(ready), **measure(server.pid, args.idle)}), flush=True)
                if heap == heaps[-1]:
                    cases = review(load_cases())
                    (args.output / "avisos.json").write_text(json.dumps(cases, ensure_ascii=False, indent=1), encoding="utf-8")
            finally:
                server.kill()
                server.wait()


if __name__ == "__main__":
    main()
