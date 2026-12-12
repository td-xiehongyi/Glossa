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


def check_ocr(request):
    """Exercise both local language files with a generated test image."""
    import base64
    import ctypes as c
    import os

    runtime = Path.cwd() / "runtime"
    with os.add_dll_directory(str(runtime)):
        api = c.CDLL(str(runtime / "tesseract50.dll"))
    ptr, num, text = c.c_void_p, c.c_int, c.c_char_p
    api.TessBaseAPICreate.restype = ptr
    api.TessBaseAPIInit3.argtypes = [ptr, text, text]
    api.TessBaseAPISetPageSegMode.argtypes = [ptr, num]
    api.TessBaseAPISetImage.argtypes = [ptr, text, num, num, num, num]
    api.TessBaseAPIGetUTF8Text.argtypes = [ptr]
    api.TessBaseAPIGetUTF8Text.restype = ptr
    api.TessDeleteText.argtypes = [ptr]
    api.TessBaseAPIDelete.argtypes = [ptr]
    handle = api.TessBaseAPICreate()
    if not handle:
        raise RuntimeError("文字识别引擎未能启动。")
    try:
        for lang in (b"chi_sim", b"eng"):
            if api.TessBaseAPIInit3(handle, b"./tessdata", lang) != 0:
                raise RuntimeError("文字识别语言数据加载失败。")
        width, height = request["width"], request["height"]
        pixels = base64.b64decode(request["ocrTest"], validate=True)
        if width <= 0 or height <= 0 or len(pixels) != width * height:
            raise ValueError("无效的识别测试图像。")
        api.TessBaseAPISetPageSegMode(handle, 7)
        api.TessBaseAPISetImage(handle, pixels, width, height, 1, width)
        result = api.TessBaseAPIGetUTF8Text(handle)
        if not result:
            raise RuntimeError("文字识别测试没有返回结果。")
        try:
            return c.string_at(result).decode("utf-8").strip()
        finally:
            api.TessDeleteText(result)
    finally:
        api.TessBaseAPIDelete(handle)


for raw in sys.stdin.buffer:
    try:
        request = json.loads(raw.decode("utf-8"))
        if "ocrTest" in request:
            reply = {"text": check_ocr(request)}
        else:
            reply = {"text": translate(request["direction"], request["text"])}
    except ImportError as exc:
        reply = {"error": "请在「设置 → 翻译引擎」里重新安装基础组件。" + str(exc)}
    except Exception as exc:
        reply = {"error": "Argos 离线翻译失败：" + str(exc)}
    print(json.dumps(reply, ensure_ascii=True), flush=True)
