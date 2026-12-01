"""Line-oriented offline CPU worker for Glossa's Argos 1.9 language packs."""
import json
import re
import sys
from functools import lru_cache
from pathlib import Path


@lru_cache(maxsize=2)
def load(direction):
    import ctranslate2
    import sentencepiece

    if direction not in ("en_zh", "zh_en"):
        raise ValueError("不支持此翻译方向。")
    folder = Path.cwd() / "models" / direction
    tokenizer = sentencepiece.SentencePieceProcessor()
    # Read bytes in Python so Windows paths with non-ASCII usernames work.
    tokenizer.LoadFromSerializedProto((folder / "sentencepiece.model").read_bytes())
    model = ctranslate2.Translator(str(folder / "model"), device="cpu", intra_threads=4)
    return tokenizer, model


def translate(direction, source):
    tokenizer, model = load(direction)
    lines = []
    for line in source.split("\n"):
        chunks = []
        for sentence in re.split(r"(?<=[。！？])|(?<=[.!?])\s+", line.strip()):
            tokens = tokenizer.encode(sentence, out_type=str)
            # Stay below the model's sequence limit, including for unpunctuated selections.
            chunks.extend(tokens[i:i + 180] for i in range(0, len(tokens), 180))
        if not chunks:
            lines.append("")
            continue
        results = model.translate_batch(chunks, beam_size=4, replace_unknowns=True,
                                        length_penalty=0.2, max_decoding_length=512)
        pieces = [tokenizer.decode(result.hypotheses[0]).replace("▁", " ").strip() for result in results]
        if any(not piece for piece in pieces):
            raise ValueError("语言包返回了空译文，请缩短选区后重试。")
        lines.append((" " if direction == "zh_en" else "").join(pieces))
    answer = "\n".join(lines).strip()
    if not answer:
        raise ValueError("语言包返回了空译文。")
    return answer


for raw in sys.stdin.buffer:
    try:
        request = json.loads(raw.decode("utf-8"))
        reply = {"text": translate(request["direction"], request["text"])}
    except ImportError as exc:
        reply = {"error": "Argos 运行环境加载失败：" + str(exc)}
    except Exception as exc:
        reply = {"error": "Argos 离线翻译失败：" + str(exc)}
    print(json.dumps(reply, ensure_ascii=True), flush=True)
