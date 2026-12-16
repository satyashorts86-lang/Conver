"""CONVER — Telegram bot. Send a video, song, photo or PDF -> pick a button -> get the converted file back.
Runs as a webhook web service (Render). Needs env BOT_TOKEN. Engines: FFmpeg, Pillow, Poppler, Ghostscript."""
import asyncio, hashlib, html, json, os, re, secrets, shutil, tempfile, time, traceback, zipfile
from collections import deque
from aiohttp import web, ClientSession, FormData, ClientTimeout
from conv import convert, ACTIONS, ConvertError, kind_of, fsize, probe_duration, parse_time

TOKEN = os.environ.get("BOT_TOKEN", "").strip()
API = f"https://api.telegram.org/bot{TOKEN}"
FILE_API = f"https://api.telegram.org/file/bot{TOKEN}"
PUBLIC_URL = (os.environ.get("PUBLIC_URL") or os.environ.get("RENDER_EXTERNAL_URL") or "").rstrip("/")
SECRET = hashlib.sha256(("conver:" + TOKEN).encode()).hexdigest()[:40]
MAX_IN = 20 * 1024 * 1024      # Telegram lets bots download files up to 20 MB
MAX_OUT = 50 * 1024 * 1024     # and send files up to 50 MB
WORKERS = int(os.environ.get("WORKERS", "1"))

jobs: dict[str, dict] = {}     # short id -> file info (callback_data is limited to 64 bytes)
errors: deque = deque(maxlen=40)
waiting_cut: dict[int, str] = {}   # chat id -> job id waiting for "0:10 0:45"
queue_sem = asyncio.Semaphore(WORKERS)
session: ClientSession | None = None


def log_error(where: str, e: BaseException | str, extra: str = ""):
    txt = e if isinstance(e, str) else "".join(traceback.format_exception(e))[-1500:]
    errors.append(f"[{time.strftime('%d.%m %H:%M:%S')}] {where} {extra}\n{txt}")
    print("ERROR", where, extra, txt, flush=True)


async def tg(method: str, **params):
    data = {k: (json.dumps(v, ensure_ascii=False) if isinstance(v, (dict, list)) else v) for k, v in params.items() if v is not None}
    async with session.post(f"{API}/{method}", data=data) as r:
        j = await r.json()
        if not j.get("ok"):
            raise RuntimeError(f"{method}: {j.get('description')}")
        return j["result"]


async def tg_file(method: str, field: str, path: str, filename: str, **params):
    fd = FormData(quote_fields=False)
    for k, v in params.items():
        if v is not None:
            fd.add_field(k, json.dumps(v, ensure_ascii=False) if isinstance(v, (dict, list)) else str(v))
    fd.add_field(field, open(path, "rb"), filename=filename)
    async with session.post(f"{API}/{method}", data=fd, timeout=ClientTimeout(total=600)) as r:
        j = await r.json()
        if not j.get("ok"):
            raise RuntimeError(f"{method}: {j.get('description')}")
        return j["result"]


def kb(rows):
    return {"inline_keyboard": [[{"text": t, "callback_data": d} for t, d in row] for row in rows]}


MENU = {
    "video": [[("🎵 MP3", "mp3"), ("🎧 M4A", "m4a"), ("🎼 WAV", "wav")],
              [("🎬 MP4", "mp4"), ("📦 MKV", "mkv"), ("🌐 WEBM", "webm")],
              [("🗜 Сжать: слабо", "vz0"), ("средне", "vz1"), ("сильно", "vz2")],
              [("🎞 GIF", "gif"), ("⭕ Кружок", "note"), ("✂️ Обрезать", "cut")]],
    "audio": [[("🎵 MP3", "mp3"), ("🎧 M4A", "m4a"), ("🎼 WAV", "wav"), ("💿 FLAC", "flac")],
              [("🟣 OGG", "ogg"), ("🔊 OPUS", "opus"), ("AAC", "aac"), ("WMA", "wma")],
              [("🗜 Сжать: слабо", "az0"), ("средне", "az1"), ("сильно", "az2")],
              [("🎙 Голосовое", "voice"), ("📢 Громкость", "loud"), ("✂️ Обрезать", "cut")]],
    "image": [[("🖼 JPG", "jpg"), ("PNG", "png"), ("WEBP", "webp"), ("HEIC", "heic")],
              [("📄 PDF", "pdf"), ("AVIF", "avif"), ("BMP", "bmp"), ("ICO", "ico")],
              [("🗜 Сжать: слабо", "iz0"), ("средне", "iz1"), ("сильно", "iz2")],
              [("🏷 Стикер", "sticker"), ("⚫ Ч/Б", "gray")]],
    "pdf":   [[("🖼 Страницы в JPG", "pjpg"), ("Страницы в PNG", "ppng")],
              [("🗜 Сжать PDF: слабо", "pz0"), ("средне", "pz1"), ("сильно", "pz2")]],
}
KIND_RU = {"video": "Видео", "audio": "Аудио", "image": "Фото", "pdf": "PDF"}

START = ("<b>CONVER</b> — конвертер видео, аудио, фото и PDF.\n\n"
         "Пришлите файл — видео, песню, голосовое, фото или PDF — и выберите, во что превратить:\n"
         "• видео → MP3, MP4, GIF, кружок, сжать\n• музыка → MP3, M4A, WAV, FLAC, голосовое, сжать\n"
         "• фото → JPG, PNG, WEBP, HEIC, PDF, стикер, сжать\n• PDF → картинки, сжать\n\n"
         "Фото лучше отправлять <b>файлом</b> (📎 → Файл) — так Telegram не ухудшит качество.\n"
         "Ограничение Telegram для ботов: файл до <b>20 МБ</b>, результат до <b>50 МБ</b>.\n\n"
         "Нашли ошибку — /report, пришлите отчёт разработчику.")


def describe_media(m: dict):
    """-> (file_id, name, size, kind) or None"""
    if m.get("document"):
        d = m["document"]; name = d.get("file_name") or "file"; k = kind_of(name, d.get("mime_type"))
        return d["file_id"], name, d.get("file_size", 0), k
    if m.get("video"):
        v = m["video"]; return v["file_id"], v.get("file_name") or "video.mp4", v.get("file_size", 0), "video"
    if m.get("video_note"):
        v = m["video_note"]; return v["file_id"], "кружок.mp4", v.get("file_size", 0), "video"
    if m.get("animation"):
        v = m["animation"]; return v["file_id"], v.get("file_name") or "animation.mp4", v.get("file_size", 0), "video"
    if m.get("audio"):
        a = m["audio"]; name = a.get("file_name") or ((a.get("performer", "") + " - " + a.get("title", "")).strip(" -") or "audio") + ".mp3"
        return a["file_id"], name, a.get("file_size", 0), "audio"
    if m.get("voice"):
        v = m["voice"]; return v["file_id"], "голосовое.ogg", v.get("file_size", 0), "audio"
    if m.get("photo"):
        p = m["photo"][-1]; return p["file_id"], "photo.jpg", p.get("file_size", 0), "image"
    if m.get("sticker") and not m["sticker"].get("is_animated") and not m["sticker"].get("is_video"):
        s = m["sticker"]; return s["file_id"], "sticker.webp", s.get("file_size", 0), "image"
    return None


async def on_message(m: dict):
    chat = m["chat"]["id"]; text = (m.get("text") or "").strip()
    if text.startswith("/start") or text.startswith("/help"):
        return await tg("sendMessage", chat_id=chat, text=START, parse_mode="HTML")
    if text.startswith("/report"):
        rep = "CONVER бот — отчёт об ошибках\n\n" + ("\n\n".join(list(errors)[-12:]) or "Ошибок нет.")
        return await tg("sendMessage", chat_id=chat, text=rep[-3900:])
    if text and chat in waiting_cut:
        jid = waiting_cut.pop(chat); j = jobs.get(jid)
        parts = re.split(r"[\s\-–—]+", text)
        try:
            a = parse_time(parts[0]); b = parse_time(parts[1]) if len(parts) > 1 else 0
            if b and b <= a: raise ValueError
        except Exception:
            waiting_cut[chat] = jid
            return await tg("sendMessage", chat_id=chat, text="Не понял время. Напишите начало и конец, например: <code>0:15 1:30</code>", parse_mode="HTML")
        if not j: return await tg("sendMessage", chat_id=chat, text="Файл устарел — отправьте его ещё раз.")
        return asyncio.create_task(run_job(chat, None, jid, "cut", {"start": a, "end": b}))
    info = describe_media(m)
    if not info:
        if text: return await tg("sendMessage", chat_id=chat, text="Пришлите файл: видео, музыку, фото или PDF 📎")
        return
    fid, name, size, kind = info
    if kind == "office":
        return await tg("sendMessage", chat_id=chat, text="Word, Excel, PowerPoint и электронные книги конвертирует CONVER для Windows. Бот умеет видео, аудио, фото и PDF.")
    if not kind:
        return await tg("sendMessage", chat_id=chat, text=f"Не знаю, что делать с «{name}». Подходят видео, аудио, фото и PDF.")
    if size and size > MAX_IN:
        return await tg("sendMessage", chat_id=chat, text=f"Файл {fsize(size)} — больше 20 МБ. Telegram не даёт ботам скачивать файлы больше 20 МБ. Сожмите его в приложении CONVER или пришлите покороче.")
    jid = secrets.token_hex(5)
    jobs[jid] = {"file_id": fid, "name": name, "size": size, "kind": kind, "t": time.time()}
    if len(jobs) > 3000:
        for k in sorted(jobs, key=lambda k: jobs[k]["t"])[:1000]: jobs.pop(k, None)
    rows = [[(t, f"{jid}:{a}") for t, a in row] for row in MENU[kind]]
    await tg("sendMessage", chat_id=chat, reply_to_message_id=m["message_id"],
             text=f"{KIND_RU[kind]}: <b>{html.escape(name)}</b>" + (f" · {fsize(size)}" if size else "") + "\nВо что превратить?",
             parse_mode="HTML", reply_markup=kb(rows))


async def on_callback(q: dict):
    data = q.get("data", ""); chat = q["message"]["chat"]["id"]; mid = q["message"]["message_id"]
    if data.startswith("rep:"):
        await tg("answerCallbackQuery", callback_query_id=q["id"])
        rep = "CONVER бот — отчёт об ошибке\n\n" + "\n\n".join(list(errors)[-3:])
        return await tg("sendMessage", chat_id=chat, text=rep[-3900:] + "\n\nПерешлите это сообщение разработчику.")
    jid, _, act = data.partition(":")
    if jid not in jobs:
        return await tg("answerCallbackQuery", callback_query_id=q["id"], text="Файл устарел — отправьте его ещё раз", show_alert=True)
    if act == "cut":
        waiting_cut[chat] = jid
        await tg("answerCallbackQuery", callback_query_id=q["id"])
        return await tg("sendMessage", chat_id=chat, text="✂️ Напишите начало и конец, например <code>0:15 1:30</code>\n(только начало — до конца файла: <code>0:15</code>)", parse_mode="HTML")
    await tg("answerCallbackQuery", callback_query_id=q["id"], text="Конвертирую…")
    asyncio.create_task(run_job(chat, mid, jid, act, {}))


async def run_job(chat: int, menu_mid, jid: str, act: str, extra: dict):
    j = jobs[jid]; label = ACTIONS.get(act, {}).get("ru", act)
    st = await tg("sendMessage", chat_id=chat, text=f"⏳ {label}: в очереди…")
    work = tempfile.mkdtemp(prefix="conver-")
    try:
        async with queue_sem:
            await tg("editMessageText", chat_id=chat, message_id=st["message_id"], text=f"⏳ {label}: скачиваю…")
            f = await tg("getFile", file_id=j["file_id"])
            src = os.path.join(work, "in_" + re.sub(r"[^\w.\-]+", "_", j["name"])[-60:])
            async with session.get(f"{FILE_API}/{f['file_path']}", timeout=ClientTimeout(total=300)) as r:
                if r.status != 200: raise ConvertError("Не удалось скачать файл из Telegram")
                with open(src, "wb") as o:
                    async for chunk in r.content.iter_chunked(1 << 16): o.write(chunk)
            await tg("editMessageText", chat_id=chat, message_id=st["message_id"], text=f"⚙️ {label}: конвертирую…")
            t0 = time.time()
            outs, send_as = await asyncio.to_thread(convert, src, j["name"], j["kind"], act, work, extra)
        in_size = os.path.getsize(src)
        if not outs: raise ConvertError("Движок не создал файл")
        if len(outs) > 10:   # many PDF pages -> one zip
            z = os.path.join(work, os.path.splitext(j["name"])[0] + "_страницы.zip")
            with zipfile.ZipFile(z, "w", zipfile.ZIP_DEFLATED) as zz:
                for p in outs: zz.write(p, os.path.basename(p))
            outs, send_as = [z], "document"
        total = sum(os.path.getsize(p) for p in outs)
        big = [p for p in outs if os.path.getsize(p) > MAX_OUT]
        if big: raise ConvertError(f"Результат {fsize(os.path.getsize(big[0]))} — больше 50 МБ, Telegram не даст его отправить. Выберите «Сжать» или обрежьте файл.")
        await tg("editMessageText", chat_id=chat, message_id=st["message_id"], text=f"📤 {label}: отправляю…")
        cap = f"✅ {label} · {fsize(in_size)} → {fsize(total)}" + (f" ({total * 100 // max(1, in_size)}%)" if in_size else "") + f" · {time.time() - t0:.0f} с"
        if len(outs) == 1:
            p = outs[0]; fn = os.path.basename(p)
            method, field = {"audio": ("sendAudio", "audio"), "voice": ("sendVoice", "voice"), "video": ("sendVideo", "video"), "note": ("sendVideoNote", "video_note"),
                             "sticker": ("sendSticker", "sticker"), "animation": ("sendAnimation", "animation")}.get(send_as, ("sendDocument", "document"))
            kw = {} if method in ("sendVideoNote", "sendSticker") else {"caption": cap}
            if method == "sendVideo": kw["supports_streaming"] = "true"
            if method == "sendDocument": kw["disable_content_type_detection"] = "true"
            await tg_file(method, field, p, fn, chat_id=chat, **kw)
            if method in ("sendVideoNote", "sendSticker"): await tg("sendMessage", chat_id=chat, text=cap)
        else:   # up to 10 pages: one album of files
            fd = FormData(quote_fields=False); fd.add_field("chat_id", str(chat)); media = []
            for i, p in enumerate(outs):
                key = f"f{i}"; fd.add_field(key, open(p, "rb"), filename=os.path.basename(p))
                media.append({"type": "document", "media": f"attach://{key}", **({"caption": cap} if i == len(outs) - 1 else {})})
            fd.add_field("media", json.dumps(media, ensure_ascii=False))
            async with session.post(f"{API}/sendMediaGroup", data=fd, timeout=ClientTimeout(total=600)) as r:
                jj = await r.json()
                if not jj.get("ok"): raise RuntimeError("sendMediaGroup: " + str(jj.get("description")))
        await tg("deleteMessage", chat_id=chat, message_id=st["message_id"])
    except ConvertError as e:
        log_error("convert", str(e), f"{j['name']} → {act}")
        await safe_edit(chat, st["message_id"], f"❌ {label}: {e}")
    except Exception as e:
        log_error("job", e, f"{j['name']} → {act}")
        await safe_edit(chat, st["message_id"], f"❌ {label}: не получилось ({str(e)[:200]})", kb([[("📋 Отчёт об ошибке", "rep:1")]]))
    finally:
        shutil.rmtree(work, ignore_errors=True)


async def safe_edit(chat, mid, text, markup=None):
    try: await tg("editMessageText", chat_id=chat, message_id=mid, text=text, reply_markup=markup)
    except Exception:
        try: await tg("sendMessage", chat_id=chat, text=text, reply_markup=markup)
        except Exception as e: log_error("send", e)


async def webhook(request: web.Request):
    if request.match_info.get("secret") != SECRET: return web.Response(status=403)
    upd = await request.json()
    async def handle():
        try:
            if "message" in upd: await on_message(upd["message"])
            elif "callback_query" in upd: await on_callback(upd["callback_query"])
        except Exception as e: log_error("update", e)
    asyncio.create_task(handle())
    return web.Response(text="ok")


async def health(request):
    return web.Response(text="CONVER bot " + ("ready" if TOKEN else "— нет BOT_TOKEN"))


async def on_startup(app):
    global session
    session = ClientSession(timeout=ClientTimeout(total=120))
    if not TOKEN:
        print("BOT_TOKEN is not set", flush=True); return
    if PUBLIC_URL:
        try:
            await tg("setWebhook", url=f"{PUBLIC_URL}/tg/{SECRET}", allowed_updates=["message", "callback_query"], drop_pending_updates="false", max_connections=20)
            await tg("setMyCommands", commands=[{"command": "start", "description": "Что умеет CONVER"}, {"command": "report", "description": "Отчёт об ошибках"}])
            await tg("setMyDescription", description="CONVER — конвертер видео, аудио, фото и PDF. Пришлите файл и выберите формат: MP3, MP4, GIF, кружок, голосовое, JPG, PNG, WEBP, PDF, стикер, сжатие.")
            await tg("setMyShortDescription", short_description="Конвертер видео, музыки, фото и PDF прямо в Telegram")
            print("webhook set", PUBLIC_URL, flush=True)
        except Exception as e: log_error("startup", e)


async def on_cleanup(app):
    if session: await session.close()


def main():
    app = web.Application(client_max_size=4 * 1024 * 1024)
    app.router.add_get("/", health); app.router.add_get("/healthz", health)
    app.router.add_post("/tg/{secret}", webhook)
    app.on_startup.append(on_startup); app.on_cleanup.append(on_cleanup)
    web.run_app(app, port=int(os.environ.get("PORT", "10000")))


if __name__ == "__main__":
    main()
