"""CONVER bot engine: FFmpeg for video/audio, Pillow for pictures, Poppler/Ghostscript for PDF."""
import os, re, subprocess, json, glob

class ConvertError(Exception):
    pass

VIDEO = {"mp4", "mkv", "avi", "mov", "wmv", "flv", "webm", "mpeg", "mpg", "m4v", "3gp", "ts", "mts", "m2ts", "vob", "ogv", "gif", "asf", "divx", "f4v"}
AUDIO = {"mp3", "wav", "flac", "aac", "m4a", "wma", "ogg", "oga", "opus", "aiff", "aif", "alac", "amr", "ac3", "wv", "ape", "mka", "caf"}
IMAGE = {"jpg", "jpeg", "jfif", "png", "webp", "bmp", "tif", "tiff", "heic", "heif", "avif", "ico", "tga", "jp2"}
OFFICE = {"doc", "docx", "odt", "rtf", "xls", "xlsx", "ods", "ppt", "pptx", "odp", "epub", "mobi", "fb2", "azw3", "djvu"}

ACTIONS = {
    "mp3": {"ru": "MP3"}, "m4a": {"ru": "M4A"}, "wav": {"ru": "WAV"}, "flac": {"ru": "FLAC"}, "ogg": {"ru": "OGG"}, "opus": {"ru": "OPUS"},
    "aac": {"ru": "AAC"}, "wma": {"ru": "WMA"}, "mp4": {"ru": "MP4"}, "mkv": {"ru": "MKV"}, "webm": {"ru": "WEBM"}, "gif": {"ru": "GIF"},
    "note": {"ru": "Кружок"}, "voice": {"ru": "Голосовое"}, "loud": {"ru": "Громкость"}, "cut": {"ru": "Обрезка"},
    "vz0": {"ru": "Сжатие видео (слабо)"}, "vz1": {"ru": "Сжатие видео (средне)"}, "vz2": {"ru": "Сжатие видео (сильно)"},
    "az0": {"ru": "Сжатие музыки (слабо)"}, "az1": {"ru": "Сжатие музыки (средне)"}, "az2": {"ru": "Сжатие музыки (сильно)"},
    "iz0": {"ru": "Сжатие фото (слабо)"}, "iz1": {"ru": "Сжатие фото (средне)"}, "iz2": {"ru": "Сжатие фото (сильно)"},
    "jpg": {"ru": "JPG"}, "png": {"ru": "PNG"}, "webp": {"ru": "WEBP"}, "heic": {"ru": "HEIC"}, "pdf": {"ru": "PDF"}, "avif": {"ru": "AVIF"},
    "bmp": {"ru": "BMP"}, "ico": {"ru": "ICO"}, "sticker": {"ru": "Стикер"}, "gray": {"ru": "Чёрно-белое"},
    "pjpg": {"ru": "PDF → JPG"}, "ppng": {"ru": "PDF → PNG"}, "pz0": {"ru": "Сжатие PDF (слабо)"}, "pz1": {"ru": "Сжатие PDF (средне)"}, "pz2": {"ru": "Сжатие PDF (сильно)"},
}


def ext_of(name): return os.path.splitext(name)[1].lstrip(".").lower()


def kind_of(name, mime=None):
    e = ext_of(name); mime = mime or ""
    if e == "pdf" or mime == "application/pdf": return "pdf"
    if e in VIDEO or mime.startswith("video/"): return "video"
    if e in AUDIO or mime.startswith("audio/"): return "audio"
    if e in IMAGE or mime.startswith("image/"): return "image"
    if e in OFFICE: return "office"
    return None


def fsize(b):
    b = float(b or 0)
    for u in ("Б", "КБ", "МБ", "ГБ"):
        if b < 1024 or u == "ГБ": return (f"{b:.0f}" if u in ("Б", "КБ") else f"{b:.1f}") + " " + u
        b /= 1024


def parse_time(s):
    t = 0.0
    for p in s.strip().replace(",", ".").split(":"): t = t * 60 + float(p)
    return t


def run(args, timeout=900):
    p = subprocess.run(args, capture_output=True, text=True, timeout=timeout)
    if p.returncode != 0:
        tail = "\n".join(l for l in p.stderr.strip().splitlines()[-6:])
        raise ConvertError(nice_error(tail))
    return p


def nice_error(t):
    l = t.lower()
    if "invalid data found" in l or "moov atom not found" in l: return "файл повреждён или это не медиафайл"
    if "does not contain any stream" in l or "matches no streams" in l or "output file is empty" in l or "stream map" in l: return "в файле нет нужной дорожки (например, звука в видео)"
    if "no space left" in l: return "не хватило места на сервере"
    return "ошибка FFmpeg: " + (t.splitlines()[-1] if t else "неизвестно")[:200]


def probe(path):
    p = subprocess.run(["ffprobe", "-v", "error", "-show_streams", "-show_format", "-of", "json", path], capture_output=True, text=True)
    try: return json.loads(p.stdout or "{}")
    except Exception: return {}


def probe_duration(path):
    try: return float(probe(path).get("format", {}).get("duration") or 0)
    except Exception: return 0.0


def has(info, kind): return any(s.get("codec_type") == kind and not (s.get("disposition") or {}).get("attached_pic") for s in info.get("streams", []))


def base(name): return re.sub(r"[\\/:*?\"<>|]+", "_", os.path.splitext(name)[0]).strip()[:60] or "file"


def convert(src, name, kind, act, work, extra):
    """-> (list of output paths, how to send: audio|voice|video|note|sticker|animation|document)"""
    b = base(name)
    out = lambda e, suf="": os.path.join(work, f"{b}{suf}.{e}")
    if kind in ("video", "audio"): return media(src, name, kind, act, work, extra, b, out)
    if kind == "image": return image(src, act, out)
    if kind == "pdf": return pdf(src, act, work, b, out)
    raise ConvertError("этот тип файла не поддерживается")


AUDIO_ENC = {"mp3": (["-c:a", "libmp3lame"], "mp3"), "m4a": (["-c:a", "aac", "-f", "ipod"], "m4a"), "aac": (["-c:a", "aac", "-f", "adts"], "aac"),
             "wav": (["-c:a", "pcm_s16le"], "wav"), "flac": (["-c:a", "flac"], "flac"), "ogg": (["-c:a", "libvorbis"], "ogg"),
             "opus": (["-c:a", "libopus"], "opus"), "wma": (["-c:a", "wmav2"], "wma")}


def media(src, name, kind, act, work, extra, b, out):
    info = probe(src); dur = float(info.get("format", {}).get("duration") or 0)
    has_v, has_a = has(info, "video"), has(info, "audio")
    trim = []
    if act == "cut":
        a, e = extra.get("start", 0), extra.get("end", 0)
        if dur and a >= dur: raise ConvertError(f"начало {a:.0f} с больше длины файла ({dur:.0f} с)")
        trim = ["-ss", f"{a}"] + (["-to", f"{e}"] if e else [])
    pre = ["ffmpeg", "-hide_banner", "-y"] + trim + ["-i", src]
    even = "scale=trunc(iw/2)*2:trunc(ih/2)*2"
    if act == "cut":  # keep the original format, re-encode for an exact cut
        if kind == "video" and has_v:
            o = out("mp4", "_обрезка")
            run(pre + ["-map", "0:v:0", "-map", "0:a:0?", "-c:v", "libx264", "-preset", "veryfast", "-crf", "21", "-vf", even, "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", o])
            return [o], "video"
        e = ext_of(name) if ext_of(name) in AUDIO_ENC else "mp3"
        enc, oe = AUDIO_ENC[e]; o = out(oe, "_обрезка")
        run(pre + ["-vn", "-map", "0:a:0"] + enc + (["-b:a", "192k"] if e in ("mp3", "m4a", "aac", "ogg", "opus", "wma") else []) + [o])
        return [o], "audio"
    if act in AUDIO_ENC or act.startswith("az") or act in ("voice", "loud"):
        if not has_a: raise ConvertError("в этом файле нет звука")
        if act == "voice":
            o = out("ogg", "_голосовое"); run(pre + ["-vn", "-map", "0:a:0", "-c:a", "libopus", "-b:a", "48k", "-ac", "1", "-ar", "48000", "-application", "voip", o]); return [o], "voice"
        if act == "loud":
            o = out("mp3", "_громкость"); run(pre + ["-vn", "-map", "0:a:0", "-af", "loudnorm=I=-14:TP=-1:LRA=11", "-c:a", "libmp3lame", "-b:a", "256k", "-ar", "44100", o]); return [o], "audio"
        if act.startswith("az"):
            lv = int(act[2]); target = [192, 128, 96][lv]
            src_br = int(info.get("format", {}).get("bit_rate") or 0) // 1000
            br = target if not src_br or src_br > target + 8 else max(32, int(src_br * .8) // 8 * 8)
            o = out("mp3", "_сжато"); run(pre + ["-vn", "-map", "0:a:0", "-c:a", "libmp3lame", "-b:a", f"{br}k", o]); return [o], "audio"
        enc, oe = AUDIO_ENC[act]; o = out(oe)
        if os.path.abspath(o) == os.path.abspath(src): o = out(oe, "_conver")
        br = {"mp3": ["-b:a", "320k" if kind == "audio" else "192k"], "m4a": ["-b:a", "256k"], "aac": ["-b:a", "256k"], "ogg": ["-q:a", "6"], "opus": ["-b:a", "160k"], "wma": ["-b:a", "192k"]}.get(act, [])
        run(pre + ["-vn", "-map", "0:a:0"] + enc + br + [o]); return [o], ("audio" if act in ("mp3", "m4a", "aac") else "document")
    if not has_v: raise ConvertError("в этом файле нет видео")
    if act in ("mp4", "mkv", "webm"):
        o = out(act, "_conver" if ext_of(name) == act else "")
        if act == "webm": v = ["-c:v", "libvpx-vp9", "-b:v", "0", "-crf", "33", "-deadline", "realtime", "-cpu-used", "8", "-row-mt", "1", "-c:a", "libopus", "-b:a", "128k"]
        else: v = ["-c:v", "libx264", "-preset", "veryfast", "-crf", "22", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "192k"] + (["-movflags", "+faststart"] if act == "mp4" else [])
        run(pre + ["-map", "0:v:0", "-map", "0:a:0?", "-vf", even] + v + [o]); return [o], ("video" if act == "mp4" else "document")
    if act.startswith("vz"):
        lv = int(act[2]); crf = [24, 28, 32][lv]; h = [0, 1080, 720][lv]; ab = ["160k", "128k", "96k"][lv]
        vf = (f"scale=-2:'min({h},ih)'," if h else "") + even
        o = out("mp4", "_сжато")
        run(pre + ["-map", "0:v:0", "-map", "0:a:0?", "-vf", vf, "-c:v", "libx264", "-preset", "veryfast", "-crf", str(crf), "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", ab, "-movflags", "+faststart", o])
        return [o], "video"
    if act == "gif":
        o = out("gif"); t = ["-t", "15"] if dur > 15 else []
        run(pre + t + ["-vf", "fps=12,scale='min(480,iw)':-2:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4", "-loop", "0", o])
        return [o], "document"
    if act == "note":   # round video message: square, 384 px, up to 60 s
        o = out("mp4", "_кружок")
        run(pre + ["-t", "60", "-map", "0:v:0", "-map", "0:a:0?", "-vf", "crop='min(iw,ih)':'min(iw,ih)',scale=384:384", "-c:v", "libx264", "-preset", "veryfast", "-crf", "26", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "96k", "-movflags", "+faststart", o])
        return [o], "note"
    raise ConvertError("эта кнопка не для такого файла")


def image(src, act, out):
    from PIL import Image, ImageOps
    try:
        import pillow_heif; pillow_heif.register_heif_opener()
    except Exception: pass
    try:
        im = Image.open(src); im = ImageOps.exif_transpose(im)
    except Exception: raise ConvertError("не удалось открыть картинку — файл повреждён или формат не поддерживается")
    alpha = im.mode in ("RGBA", "LA") or (im.mode == "P" and "transparency" in im.info)
    flat = lambda: (Image.alpha_composite(Image.new("RGBA", im.size, (255, 255, 255, 255)), im.convert("RGBA")).convert("RGB") if alpha else im.convert("RGB"))
    if act.startswith("iz"):
        lv = int(act[2]); q = [85, 72, 60][lv]; m = [0, 2560, 1600][lv]; x = flat()
        if m and max(x.size) > m: x.thumbnail((m, m), Image.LANCZOS)
        o = out("jpg", "_сжато"); x.save(o, "JPEG", quality=q, optimize=True, progressive=True); return [o], "document"
    if act == "sticker":
        x = im.convert("RGBA"); x.thumbnail((512, 512), Image.LANCZOS)
        if max(x.size) < 512:
            k = 512 / max(x.size); x = x.resize((max(1, round(x.width * k)), max(1, round(x.height * k))), Image.LANCZOS)
        o = out("webp", "_стикер"); x.save(o, "WEBP", quality=90); return [o], "sticker"
    if act == "gray":
        o = out("jpg", "_чб"); ImageOps.grayscale(flat()).save(o, "JPEG", quality=92); return [o], "document"
    if act == "jpg": o = out("jpg"); flat().save(o, "JPEG", quality=92, optimize=True); return [o], "document"
    if act == "png": o = out("png"); im.save(o, "PNG", optimize=True); return [o], "document"
    if act == "webp": o = out("webp"); im.save(o, "WEBP", quality=88, method=5); return [o], "document"
    if act == "bmp": o = out("bmp"); flat().save(o, "BMP"); return [o], "document"
    if act == "pdf": o = out("pdf"); flat().save(o, "PDF", resolution=150); return [o], "document"
    if act == "ico":
        o = out("ico"); x = im.convert("RGBA"); x.save(o, "ICO", sizes=[s for s in [(16, 16), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)] if s[0] <= max(x.size)] or [(16, 16)]); return [o], "document"
    if act == "heic":
        try:
            import pillow_heif
            o = out("heic"); pillow_heif.from_pillow(flat()).save(o, quality=85); return [o], "document"
        except ConvertError: raise
        except Exception as e: raise ConvertError("HEIC не получилось сохранить: " + str(e)[:100])
    if act == "avif":
        o = out("avif"); png = out("png", "_tmp"); im.save(png, "PNG")
        run(["ffmpeg", "-hide_banner", "-y", "-i", png, "-frames:v", "1", "-c:v", "libaom-av1", "-crf", "30", "-cpu-used", "6", "-still-picture", "1", "-pix_fmt", "yuv420p", o])
        os.remove(png); return [o], "document"
    raise ConvertError("эта кнопка не для фото")


def pdf(src, act, work, b, out):
    if act in ("pjpg", "ppng"):
        fmt = "jpeg" if act == "pjpg" else "png"
        run(["pdftoppm", "-r", "150", f"-{fmt}", "-l", "60", src, os.path.join(work, f"{b}_стр")])
        pages = sorted(glob.glob(os.path.join(work, f"{b}_стр*")))
        if not pages: raise ConvertError("в PDF нет страниц или он защищён паролем")
        return pages, "document"
    if act.startswith("pz"):
        lv = int(act[2]); setting = ["/printer", "/ebook", "/screen"][lv]; o = out("pdf", "_сжато")
        run(["gs", "-sDEVICE=pdfwrite", "-dCompatibilityLevel=1.5", f"-dPDFSETTINGS={setting}", "-dNOPAUSE", "-dQUIET", "-dBATCH", f"-sOutputFile={o}", src])
        if os.path.getsize(o) >= os.path.getsize(src): raise ConvertError("этот PDF уже сжат — меньше сделать не получилось")
        return [o], "document"
    raise ConvertError("эта кнопка не для PDF")
