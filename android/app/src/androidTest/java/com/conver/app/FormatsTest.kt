package com.conver.app

import android.content.Intent
import android.graphics.Bitmap
import android.net.Uri
import androidx.test.core.app.ActivityScenario
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.antonkarpenko.ffmpegkit.FFmpegKit
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File

/** Converts sample files into every format the app offers, on a real Android runtime, and writes a report. */
@RunWith(AndroidJUnit4::class)
class FormatsTest {
    private val ctx = InstrumentationRegistry.getInstrumentation().targetContext
    private val out = File(ctx.filesDir, "report").apply { mkdirs() }
    private val src = File(ctx.cacheDir, "samples").apply { mkdirs() }
    private val lines = mutableListOf<String>(); private var ok = 0; private var bad = 0

    private fun gen(name: String, vararg args: String): File { val f = File(src, name); if (!f.exists()) FFmpegKit.executeWithArguments(arrayOf("-y", *args, f.absolutePath)); return f }
    private fun inf(f: File) = InFile(Uri.fromFile(f), f.name, f.length(), null)
    private fun job(kind: JobKind, cat: Category, ins: List<File>, o: Any, label: String) {
        val j = Job(kind, cat, ins.map { inf(it) }, o, "test_{name}")
        val t0 = System.currentTimeMillis()
        val r = try { Engine.run(ctx, j); if (j.outputs.isEmpty()) "нет файла" else null } catch (e: Throwable) { e.message ?: e.javaClass.simpleName }
        val secs = (System.currentTimeMillis() - t0) / 1000.0
        if (r != null && r.contains("нет кодировщика HEIC")) { lines += "| ⚠️ | $label | | | | В эмуляторе нет аппаратного кодера HEVC (на телефонах с Android 9+ он есть) |"; return }
        if (r == null) { ok++; lines += "| ✅ | $label | ${j.outputNames.joinToString()} | ${Fmt.size(j.outSize)} | ${"%.1f".format(secs)} с |${j.note ?: ""}|" }
        else { bad++; lines += "| ❌ | $label | | | ${"%.1f".format(secs)} с | $r |" }
    }

    @Test fun everything() {
        App.ctx = ctx.applicationContext
        Ff.encoders = Caps.encoders()
        lines += "# CONVER Android — отчёт тестов\n\nЭмулятор Android ${android.os.Build.VERSION.RELEASE} (${android.os.Build.SUPPORTED_ABIS.first()}). Кодировщиков FFmpeg: ${Ff.encoders.size}.\n"
        lines += "| | Что | Результат | Размер | Время | Примечание |\n|---|---|---|---|---|---|"
        val vid = gen("sample.mp4", "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=3", "-f", "lavfi", "-i", "sine=frequency=440:duration=3", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest")
        val vid2 = gen("sample2.mp4", "-f", "lavfi", "-i", "testsrc=size=640x360:rate=25:duration=2", "-f", "lavfi", "-i", "sine=frequency=660:duration=2", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest")
        val wav = gen("sample.wav", "-f", "lavfi", "-i", "sine=frequency=440:duration=3", "-ac", "2")
        val wav2 = gen("sample2.wav", "-f", "lavfi", "-i", "sine=frequency=880:duration=2", "-ac", "2")
        val png = gen("sample.png", "-f", "lavfi", "-i", "testsrc2=size=800x600", "-frames:v", "1")
        val png2 = gen("sample2.png", "-f", "lavfi", "-i", "smptebars=size=800x600", "-frames:v", "1")
        val txt = File(src, "sample.txt").apply { writeText("Привет! Это тест CONVER.\nВторая строка.\n".repeat(40)) }

        lines += "| | **Видео** | | | | |"
        for (f in Formats.outputs(Category.Video)) job(JobKind.Convert, Category.Video, listOf(vid), VideoOpt(format = f.ext, quality = 50, speed = "fastest", width = if (f.ext == "gif" || f.ext == "apng") 320 else 0), "MP4 → ${f.name}")
        val codecs = Ff.videoCodecs.map { it.first }.filter { it != "auto" && it != "copy" }
        for (c in codecs) { val fmt = Ff.containers.entries.firstOrNull { c in it.value.video && it.key in setOf("mkv", "mp4", "avi", "webm") }?.key ?: "mkv"; job(JobKind.Convert, Category.Video, listOf(vid), VideoOpt(format = fmt, codec = c, quality = 50, speed = "fastest"), "Кодек $c → ${fmt.uppercase()}") }
        job(JobKind.Convert, Category.Video, listOf(vid), VideoOpt(format = "mp4", codec = "copy"), "Без перекодирования")
        job(JobKind.Convert, Category.Video, listOf(vid), VideoOpt(format = "mp4", width = 1080, height = 1920, aspect = "9:16", rotate = 90, flipH = true, trimStart = 0.5, trimEnd = 2.5, watermarkText = "CONVER", normalize = true, speed = "fastest"), "Функции: размер, 9:16, поворот, обрезка, водяной знак, громкость")
        job(JobKind.Convert, Category.Video, listOf(vid), VideoOpt(format = "mp4", mode = QualityMode.TargetSize, targetMb = 0.2, speed = "fastest"), "Размер файла 0.2 МБ")
        job(JobKind.Convert, Category.Video, listOf(vid), VideoOpt(format = "mp4", mode = QualityMode.Bitrate, bitrateKbps = 500, speed = "fastest", fps = 15.0, audio = "remove"), "Битрейт 500, 15 fps, без звука")
        job(JobKind.Convert, Category.Video, listOf(vid), VideoOpt(format = "mp4", splitMinutes = 0.02, speed = "fastest"), "Разделить на части")
        job(JobKind.MergeVideo, Category.Video, listOf(vid, vid2), VideoOpt(format = "mp4", speed = "fastest"), "Объединить 2 видео")
        job(JobKind.ExtractAudio, Category.Audio, listOf(vid), AudioOpt(format = "mp3"), "Извлечь звук → MP3")
        for (p in Profiles.builtIn.filter { it.cat == Category.Video }) job(JobKind.Convert, Category.Video, listOf(vid), Store.fromJson(Store.toJson(p.opt), VideoOpt::class.java).apply { speed = "fastest" }, "Профиль: ${p.name}")

        lines += "| | **Аудио** | | | | |"
        for (f in Formats.outputs(Category.Audio)) job(JobKind.Convert, Category.Audio, listOf(wav), AudioOpt(format = f.ext), "WAV → ${f.name}")
        for (f in listOf("mp3", "flac", "ogg", "opus", "m4a", "amr")) { val s = gen("in.$f", "-i", wav.absolutePath, *(if (f == "amr") arrayOf("-ar", "8000", "-ac", "1") else emptyArray())); job(JobKind.Convert, Category.Audio, listOf(s), AudioOpt(format = "wav"), "${f.uppercase()} → WAV (чтение)") }
        job(JobKind.Convert, Category.Audio, listOf(wav), AudioOpt(format = "mp3", bitrate = 96, sampleRate = 22050, channels = 1, normalize = true, trimStart = 0.5, trimEnd = 2.0), "Функции: моно, 22 кГц, громкость, обрезка")
        job(JobKind.MergeAudio, Category.Audio, listOf(wav, wav2), AudioOpt(format = "mp3"), "Объединить 2 аудио")
        for (p in Profiles.builtIn.filter { it.cat == Category.Audio }) job(JobKind.Convert, Category.Audio, listOf(wav), p.opt, "Профиль: ${p.name}")

        lines += "| | **Фото** | | | | |"
        for (f in Formats.outputs(Category.Image)) job(if (f.ext == "pdf") JobKind.ImagesToPdf else JobKind.Convert, Category.Image, listOf(png), ImageOpt(format = f.ext), "PNG → ${f.name}")
        for (f in listOf("jpg", "webp", "bmp", "tiff", "gif", "tga")) { val s = gen("in_img.$f", "-i", png.absolutePath, "-frames:v", "1"); job(JobKind.Convert, Category.Image, listOf(s), ImageOpt(format = "png"), "${f.uppercase()} → PNG (чтение)") }
        job(JobKind.Convert, Category.Image, listOf(png), ImageOpt(format = "jpg", width = 400, rotate = 90, flipV = true, gray = true, dpi = 300, strip = true, quality = 80), "Функции: размер, поворот, серый, 300 DPI")
        job(JobKind.Convert, Category.Image, listOf(png2), ImageOpt(format = "png", background = "transparent", backgroundFuzz = 10), "Удалить фон")
        job(JobKind.Convert, Category.Image, listOf(png), ImageOpt(format = "jpg", scalePercent = 50, background = "color", backgroundColor = "#FF0000"), "Масштаб 50%, цвет фона")
        job(JobKind.Convert, Category.Image, listOf(png), ImageOpt(format = "jpg", quality = 60, maxSide = 400, strip = true), "Сжать фото (сильно, до 400 пикс.)")
        job(JobKind.Convert, Category.Audio, listOf(wav), AudioOpt(format = "mp3", bitrate = 96, copyIfPossible = false), "Сжать музыку (96 кбит/с)")
        job(JobKind.ImagesToGif, Category.Image, listOf(png, png2), ImageOpt(format = "gif", gifDelay = 300), "GIF из 2 изображений")
        for (p in Profiles.builtIn.filter { it.cat == Category.Image }) job(JobKind.Convert, Category.Image, listOf(png), p.opt, "Профиль: ${p.name}")

        lines += "| | **Документы** | | | | |"
        val pdfSrc = File(src, "multi.pdf")
        run { val j = Job(JobKind.ImagesToPdf, Category.Document, listOf(inf(png), inf(png2)), DocOpt("pdf")); Engine.run(ctx, j); ctx.contentResolver.openInputStream(j.outputs[0])!!.use { i -> pdfSrc.outputStream().use { i.copyTo(it) } } }
        job(JobKind.ImagesToPdf, Category.Document, listOf(png, png2), DocOpt("pdf"), "2 изображения → PDF")
        job(JobKind.Convert, Category.Document, listOf(pdfSrc), DocOpt("png", 100), "PDF → PNG (2 страницы)")
        job(JobKind.Convert, Category.Document, listOf(pdfSrc), DocOpt("jpg", 150), "PDF → JPG")
        job(JobKind.Convert, Category.Document, listOf(txt), DocOpt("pdf"), "TXT → PDF")

        lines += "\n**Итого: $ok из ${ok + bad} успешно.**"
        File(out, "android-test-report.md").writeText(lines.joinToString("\n"))
        lines.forEach { android.util.Log.i("CONVER_TEST", it) }
        assertEquals("Ошибки: см. android-test-report.md", 0, bad)
    }

    @Test fun screenshots() {
        App.ctx = ctx.applicationContext
        val png = gen("shot.png", "-f", "lavfi", "-i", "testsrc2=size=800x600", "-frames:v", "1")
        val vid = gen("shot.mp4", "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=6", "-f", "lavfi", "-i", "sine=frequency=330:duration=6", "-af", "volume='0.2+0.8*abs(sin(t*2))':eval=frame", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest")
        val aud = gen("song.mp3", "-f", "lavfi", "-i", "sine=frequency=220:duration=20", "-af", "volume='0.1+0.9*abs(sin(t*1.3))':eval=frame")
        val ui = InstrumentationRegistry.getInstrumentation().uiAutomation
        val sc = ActivityScenario.launch<MainActivity>(Intent(ctx, MainActivity::class.java))
        fun snap(n: String) { Thread.sleep(1500); ui.takeScreenshot()?.let { b -> File(out, "$n.png").outputStream().use { b.compress(Bitmap.CompressFormat.PNG, 100, it) } } }
        snap("0-home")
        sc.onActivity { it.tourAdd(listOf(Uri.fromFile(vid))) }; Thread.sleep(2500); snap("1-video")
        sc.onActivity { it.tourScroll(330) }; snap("1b-video-wave")
        sc.onActivity { it.tourAdd(listOf(Uri.fromFile(aud))) }; Thread.sleep(2500); snap("2-audio")
        sc.onActivity { it.tourScroll(300) }; snap("2b-audio-wave")
        sc.onActivity { it.tourAdd(listOf(Uri.fromFile(png))) }; snap("3-image")
        sc.onActivity { it.tourCompress(Category.Image) }; Thread.sleep(2500); snap("3b-compress-photo")
        sc.onActivity { it.tourCompress(Category.Audio) }; Thread.sleep(1500); snap("3c-compress-music")
        sc.onActivity { it.tourShow("doc") }; snap("4-docs")
        sc.onActivity { it.convert(Category.Image) }; Thread.sleep(3000); snap("5-queue")
        sc.onActivity { it.tourView() }; Thread.sleep(1500); snap("5b-viewer")
        InstrumentationRegistry.getInstrumentation().uiAutomation.performGlobalAction(android.accessibilityservice.AccessibilityService.GLOBAL_ACTION_BACK); Thread.sleep(500)
        sc.onActivity { it.tourShow("home") }; snap("6-home-files")
        sc.onActivity { it.tourShow("settings") }; snap("7-settings")
        sc.close()
    }
}
