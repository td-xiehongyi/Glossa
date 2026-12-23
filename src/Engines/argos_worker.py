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


@lru_cache(maxsize=1)
def ocr_engine():
    """Keep only language data warm. Clear the image after each recognition."""
    import atexit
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
    api.TessBaseAPISetSourceResolution.argtypes = [ptr, num]
    api.TessBaseAPIGetUTF8Text.argtypes = [ptr]
    api.TessBaseAPIGetUTF8Text.restype = ptr
    api.TessBaseAPIMeanTextConf.argtypes = [ptr]
    api.TessBaseAPIClear.argtypes = [ptr]
    api.TessDeleteText.argtypes = [ptr]
    api.TessBaseAPIDelete.argtypes = [ptr]
    handle = api.TessBaseAPICreate()
    if not handle:
        raise RuntimeError("文字识别引擎未能启动。")
    # A combined Init3 can succeed with one missing language. Check both individually.
    for lang in (b"chi_sim", b"eng", b"eng+chi_sim"):
        if api.TessBaseAPIInit3(handle, b"./tessdata", lang) != 0:
            api.TessBaseAPIDelete(handle)
            raise RuntimeError("文字识别语言数据加载失败。")
    atexit.register(api.TessBaseAPIDelete, handle)
    return api, handle


def read_image(image, mode):
    import ctypes as c
    api, handle = ocr_engine()
    height, width = image.shape
    pixels = image.tobytes()
    try:
        api.TessBaseAPISetPageSegMode(handle, mode)
        api.TessBaseAPISetImage(handle, pixels, width, height, 1, width)
        api.TessBaseAPISetSourceResolution(handle, 240)
        result = api.TessBaseAPIGetUTF8Text(handle)
        if not result:
            return "", 0
        try:
            text = c.string_at(result).decode("utf-8").strip()
            return text, api.TessBaseAPIMeanTextConf(handle)
        finally:
            api.TessDeleteText(result)
    finally:
        api.TessBaseAPIClear(handle)


def recognize(request):
    # One JSON header followed by exactly width * height grayscale bytes.
    # Consume them before native initialization so an error cannot desync the next request.
    width, height = request["width"], request["height"]
    if width < 1 or height < 1 or width * height > 16777216:
        raise ValueError("请缩小框选区域。")
    buf = sys.stdin.buffer.read(width * height)
    if len(buf) != width * height:
        raise ValueError("图像数据不完整。")
    import numpy as np

    gray = np.frombuffer(buf, np.uint8).reshape(height, width)
    hist = np.bincount(gray.ravel(), minlength=256).cumsum()
    tail = max(1, gray.size // 2000)
    low, high = (int(x) for x in np.searchsorted(hist, [tail, gray.size - tail]))
    if high - low < 10:
        return ""
    levels = np.clip((np.arange(256) - low) * (255 / (high - low)), 0, 255).astype(np.uint8)
    if hist[(low + high) // 2] > gray.size // 2:
        levels = 255 - levels
    gray = levels[gray]
    ink = (gray < 140).sum(axis=1) >= max(2, width // 400)
    rows = np.flatnonzero(ink)
    if len(rows) < 3:
        return ""
    # Distinguish a single caption, a block and separate interface labels.
    gaps = np.diff(rows)
    mode = 7 if gaps.max() < 5 else (11 if gaps.max() > max(24, height // 5) else 6)
    image = np.pad(gray, 12, constant_values=255)
    text, score = read_image(image, mode)
    if not text or score < 65:
        binary = (image >= 145).astype(np.uint8) * 255
        alternative, confidence = read_image(binary, 6 if mode != 6 else 11)
        if alternative and (not text or confidence > score):
            text, score = alternative, confidence
    if score < 20 or not any(ch.isalnum() for ch in text):
        return ""
    text = re.sub(r"(?<=[\u3400-\u9fff])[ \t]+(?=[\u3400-\u9fff，。！？：；])", "", text)
    return re.sub(r"\n{3,}", "\n\n", text)


for raw in sys.stdin.buffer:
    try:
        request = json.loads(raw.decode("utf-8"))
        if request.get("ocr"):
            reply = {"text": recognize(request)}
        else:
            reply = {"text": translate(request["direction"], request["text"])}
    except ImportError as exc:
        reply = {"error": "请在「设置 → 组件管理」里重新安装基础组件。" + str(exc)}
    except Exception as exc:
        reply = {"error": "本地处理失败：" + str(exc)}
    print(json.dumps(reply, ensure_ascii=True), flush=True)
