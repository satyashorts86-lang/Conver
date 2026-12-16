<p align="center"><img src="logo/logo-512.png" width="130"></p>
<h1 align="center">CONVER</h1>
<p align="center">Универсальный конвертер видео, аудио, изображений и документов для Windows</p>

## Скачать и установить

1. Откройте **[Releases](../../releases/latest)** и скачайте `CONVER-Setup.exe`.
2. Запустите установщик (Windows 10/11, 64-бит). FFmpeg, ImageMagick, Pandoc и Poppler уже внутри.
3. Для Word/Excel/PowerPoint и электронных книг: CONVER → **Настройки → Движки** → «Установить» у LibreOffice и Calibre
   (через winget, официальные сборки). После этого всё работает без интернета.

В каждом выпуске лежит `test-report.md` — отчёт автоматической проверки **каждого** формата и функции на Windows.

## Что умеет

| Раздел | Движок | Запись | Только чтение |
|---|---|---|---|
| Видео | FFmpeg | MP4, MKV, AVI, MOV, WMV, FLV, WebM, MPEG, MPG, M4V, 3GP, TS, MTS, M2TS, VOB, OGV, ASF, DivX, Xvid, MXF, GIF, APNG | RMVB, F4V и др. |
| Кодеки видео | FFmpeg | H.264, H.265/HEVC, AV1, VP8, VP9, MPEG-2, MPEG-4, ProRes, DNxHD/DNxHR, WMV, Theora; GPU: NVIDIA NVENC, Intel QSV, AMD AMF | |
| Аудио | FFmpeg | MP3, WAV, FLAC, AAC, M4A, WMA, OGG, OPUS, AIFF, ALAC, AMR, AC3, DTS, WavPack, TTA, CAF | APE |
| Изображения | ImageMagick | JPG, PNG, WEBP, BMP, GIF, TIFF, ICO, SVG (растр внутри SVG), AVIF, PSD, TGA, DDS, JP2, PDF | HEIC/HEIF, RAW (CR2, NEF, ARW, DNG…) |
| Документы | LibreOffice, Pandoc, Poppler | PDF, DOCX, DOC, ODT, RTF, TXT, HTML, MD, XLSX, XLS, ODS, CSV, PPTX, PPT, ODP, PNG/JPG (страницы PDF) | |
| Электронные книги | Calibre, Pandoc | EPUB, MOBI, AZW3, FB2, PDF | |

**Не поддерживается** (и честно об этом говорится в программе): MIDI (это ноты, а не звук), запись APE и HEIC/HEIF (нет свободных кодировщиков в составе).

**Видео:** разрешение (до 8K), FPS, битрейт / качество / целевой размер файла, соотношение сторон (поля, обрезка, растягивание), обрезка по времени, деление на части, объединение, извлечение и удаление звука, нормализация громкости, водяной знак (текст или логотип), поворот и отражение, GPU/CPU, число потоков, предпросмотр с «шторкой» и расчёт размера по реальному пробному фрагменту.
**Аудио:** битрейт, частота, моно/стерео, 16/24 бит, без перекодирования при совпадении кодека, обрезка, объединение, нормализация EBU R128.
**Изображения:** размер, качество, удаление/замена однотонного фона, поворот/отражение, sRGB/CMYK/серый, ICC-профиль, DPI, удаление метаданных, GIF и PDF из нескольких изображений.
**Документы:** PDF ↔ Word, PDF → изображения/текст/HTML/EPUB, изображения → PDF, Excel → CSV/PDF, PowerPoint → PDF/изображения, TXT/Markdown → PDF, EPUB → PDF/MOBI/AZW3/FB2.
**Пакетно:** перетаскивание файлов и папок, автоопределение типа, единый формат для всех, свои настройки для отдельных файлов, очередь, параллельная обработка, пауза (процессы реально приостанавливаются), отмена, повтор неудачных, прогресс каждого файла и общий.
**Ещё:** профили YouTube, TikTok/Reels/Shorts, Instagram, Telegram, WhatsApp, Discord, ProRes/DNxHR для монтажа; свои профили; шаблон имени (`{name}`, `{fmt}`, `{date}`, `{time}`); история в SQLite; отчёт об ошибке.

**Надёжность:** оригиналы не меняются; результат пишется во временную папку, проверяется (FFprobe / ImageMagick / сигнатуры файлов) и только потом переносится; временные файлы удаляются; ошибки объясняются по-русски.

## Сборка из исходников

```powershell
# .NET 8 SDK, PowerShell 7, GitHub CLI, 7-Zip
./tools/get-engines.ps1                         # скачать FFmpeg, ImageMagick, Pandoc, Poppler в engines/
$env:CONVER_ENGINES = "$pwd\engines"
dotnet run --project tests/Conver.Tests         # тест всех форматов → test-report.md
dotnet publish src/Conver/Conver.csproj -c Release -r win-x64 --self-contained -o publish
Copy-Item engines publish/engines -Recurse
iscc installer.iss                              # установщик → out/CONVER-Setup.exe
```

Всё это делает GitHub Actions при каждом изменении (`.github/workflows/build.yml`).

## Структура

- `src/Conver.Core` — ядро: форматы, команды движков, очередь, проверка результата, SQLite.
- `src/Conver` — интерфейс WPF (.NET 8).
- `tests/Conver.Tests` — сквозной тест всех форматов и функций.
- `tools/get-engines.ps1` — загрузка движков. `installer.iss` — установщик Inno Setup.

## Лицензии движков

FFmpeg (GPL v3, сборка BtbN), ImageMagick (ImageMagick License), Pandoc (GPL v2+), Poppler (GPL v2), LibreOffice (MPL 2.0, ставится отдельно), Calibre (GPL v3, ставится отдельно).
