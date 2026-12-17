"""V0.2 H6.3: can a small Spanish language model on the CPU see a real word in the wrong place?

python modelo.py <model folder> <LanguageTool folder> [int8] [every Nth correct example, 7]

Needs torch (CPU) and transformers. Hides each word in turn and compares it with similar words from the model's vocabulary:
it alerts when one of them fits much better. The limits come from half of the correct sentences (1 false alert per 100) and
from the same half with one word broken; everything printed as «examen» comes from sentences that did not choose them.
"""
import csv, pathlib, random, re, statistics, sys, time

import torch
from transformers import AutoModelForMaskedLM, PreTrainedTokenizerFast

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import bench, puntuacion

WORD = re.compile(r"[^\W\d_]+")
MIN_LETTERS = 4
MAX_FALSE = 0.01
FLOORS = (-1.0, -2.0, -3.0, -4.0, -6.0, -99.0)


def distance(a: str, b: str, limit: int = 2) -> int:
    """Edit distance, a swap of neighbours counts once; limit + 1 when it is over the limit."""
    if abs(len(a) - len(b)) > limit:
        return limit + 1
    before, row = [], list(range(len(b) + 1))
    for i, x in enumerate(a, 1):
        new = [i]
        for j, y in enumerate(b, 1):
            cost = min(row[j] + 1, new[j - 1] + 1, row[j - 1] + (x != y))
            if i > 1 and j > 1 and x == b[j - 2] and a[i - 2] == y:
                cost = min(cost, before[j - 2] + 1)
            new.append(cost)
        before, row = row, new
        if min(row) > limit:
            return limit + 1
    return row[-1]


class Checker:
    def __init__(self, folder: str) -> None:
        self.tokenizer = PreTrainedTokenizerFast(tokenizer_file=f"{folder}/tokenizer.json")
        known = self.tokenizer.get_vocab()
        self.tokenizer.mask_token = next(m for m in ("[MASK]", "<mask>", "<|mask|>") if m in known)
        self.tokenizer.pad_token = next(p for p in ("[PAD]", "<pad>", "<|pad|>") if p in known)
        self.model = AutoModelForMaskedLM.from_pretrained(folder, dtype=torch.float32).eval()
        self.lower = self.tokenizer.tokenize("Hola")[0].strip("▁Ġ").islower()
        self.words = self.whole_words()
        self.similar: dict[str, list[tuple[str, int, int]]] = {}

    def whole_words(self) -> dict[str, int]:
        pieces = self.tokenizer.get_vocab()
        marked = any(piece.startswith(("▁", "Ġ")) for piece in pieces)
        found = {}
        for piece, number in pieces.items():
            text = self.tokenizer.convert_tokens_to_string([piece]).strip() if marked else piece
            starts = piece.startswith(("▁", "Ġ")) if marked else not piece.startswith("##")
            if starts and len(text) >= 3 and WORD.fullmatch(text) and text.islower():
                found[text] = number
        return found

    def candidates(self, word: str) -> list[tuple[str, int, int]]:
        if word not in self.similar:
            limit = 1 if len(word) < 5 else 2
            near = ((other, number, distance(word, other, limit)) for other, number in self.words.items() if other != word)
            self.similar[word] = [x for x in near if x[2] <= limit]
        return self.similar[word]

    @torch.inference_mode()
    def best(self, text: str) -> dict[float, tuple[float, str]]:
        """For each floor, how much better the best replacement fits (log) and the sentence with it. A replacement only
        counts for a floor when the model finds it at least that likely there."""
        source = text.lower() if self.lower else text
        coded = self.tokenizer(source, return_offsets_mapping=True)
        ids, offsets = coded["input_ids"], coded["offset_mapping"]
        rows, spots = [], []
        for word in WORD.finditer(source):
            if len(word[0]) < MIN_LETTERS or text[word.start()].isupper() or word[0] in bench.VOCABULARY or not self.candidates(word[0]):
                continue
            # The space before the word may belong to its first piece.
            own = [k for k, (a, b) in enumerate(offsets) if b > word.start() and a < word.end() and b > a]
            spots.append(word)
            for count in sorted({1, len(own)}):
                rows.append((word, [ids[k] for k in own], count, own[0],
                             ids[:own[0]] + [self.tokenizer.mask_token_id] * count + ids[own[-1] + 1:]))
        none = {floor: (float("-inf"), text) for floor in FLOORS}
        if not rows:
            return none
        length = max(len(row[4]) for row in rows)
        batch = torch.tensor([row[4] + [self.tokenizer.pad_token_id] * (length - len(row[4])) for row in rows])
        seen = torch.tensor([[1] * len(row[4]) + [0] * (length - len(row[4])) for row in rows])
        logits = self.model(input_ids=batch, attention_mask=seen).logits
        own_score, one_mask = {}, {}
        for i, (word, own, count, at, _) in enumerate(rows):
            scores = torch.log_softmax(logits[i, at:at + count], dim=-1)
            if count == len(own):
                own_score[word] = sum(scores[k, n].item() for k, n in enumerate(own))
            if count == 1:
                one_mask[word] = scores[0].tolist()
        found = none
        for word in spots:
            for other, number, far in self.candidates(word[0]):
                fit = one_mask[word][number]
                gain = fit - own_score[word] - 1.5 * (far - 1)
                for floor in FLOORS:
                    if fit >= floor and gain > found[floor][0]:
                        found = found | {floor: (gain, text[:word.start()] + other + text[word.end():])}
        return found


def percentile(values: list[float], share: float) -> float:
    return sorted(values)[min(len(values) - 1, int(len(values) * share))]


def main() -> None:
    torch.set_num_threads(4)
    checker = Checker(sys.argv[1])
    options = sys.argv[3:]
    if "int8" in options:
        checker.model = torch.ao.quantization.quantize_dynamic(checker.model, {torch.nn.Linear}, dtype=torch.qint8)
    every = next((int(x) for x in options if x.isdigit()), 7)
    with open(bench.HERE / "sentido.tsv", encoding="utf-8", newline="") as file:
        cases = list(csv.DictReader(file, delimiter="\t", quoting=csv.QUOTE_NONE))
    right = puntuacion.correct_examples(pathlib.Path(sys.argv[2]))[::every]
    right += [case["texto"] for case in bench.load_cases() if not case["esperado"]]
    results = [checker.best(text) for text in right]
    times = []
    for text in right:  # again, with the similar words already found
        started = time.perf_counter()
        checker.best(text)
        times.append((time.perf_counter() - started) * 1000)
    tuning, exam = results[::2], results[1::2]
    broken = [checker.best(text) for text in break_words(checker, right[::2])]
    limits = {floor: percentile([r[floor][0] for r in tuning], 1 - MAX_FALSE) for floor in FLOORS}
    caught = {floor: sum(r[floor][0] > limits[floor] for r in broken) for floor in FLOORS}
    floor = max(FLOORS, key=caught.__getitem__)
    limit = limits[floor]
    print("errores sintéticos vistos con cada suelo:", caught, "de", len(broken))
    print(f"suelo {floor}, umbral {limit:.1f}; avisos falsos en el examen: {sum(r[floor][0] > limit for r in exam)}/{len(exam)}")
    for text, result in zip(right[1::2], exam):
        if result[floor][0] > limit:
            print(f"   aviso falso {result[floor][0]:5.1f} {text} -> {result[floor][1]}")
    for group in ("ajuste", "examen"):
        seen = [(case, *checker.best(case["texto"])[floor]) for case in cases if case["grupo"] == group]
        alerts = [x for x in seen if x[1] > limit]
        exact = sum(x[2].lower() == x[0]["esperado"].lower() for x in alerts)
        print(f"{group}: avisa {len(alerts)}/{len(seen)}, corrección exacta {exact}")
        for case, gain, fixed in seen:
            print(f"   {'AVISA' if gain > limit else '  -  '} {gain:5.1f} {case['texto']} -> {fixed}")
    print(f"tiempo por frase: p50 {statistics.median(times):.0f} ms, p95 {percentile(times, 0.95):.0f} ms")


def break_words(checker: Checker, texts: list[str]) -> list[str]:
    """The same sentences with one word changed for a similar one."""
    chance, broken = random.Random(7), []
    for text in texts:
        words = [m for m in WORD.finditer(text) if len(m[0]) >= MIN_LETTERS and m[0].islower() and checker.candidates(m[0])]
        if words:
            word = chance.choice(words)
            broken.append(text[:word.start()] + chance.choice(checker.candidates(word[0]))[0] + text[word.end():])
    return broken


if __name__ == "__main__":
    main()
