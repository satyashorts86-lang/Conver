package com.conver.app

import android.content.ContentValues
import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.ImageDecoder
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import androidx.documentfile.provider.DocumentFile
import androidx.heifwriter.HeifWriter
import com.antonkarpenko.ffmpegkit.FFmpegKit
import com.antonkarpenko.ffmpegkit.FFmpegKitConfig
import com.antonkarpenko.ffmpegkit.ReturnCode
import java.io.File
import java.util.concurrent.CountDownLatch

/** Runs one job: temp folder → engine → integrity check → save (originals are only read, never changed). */
object Engine {
    fun tempRoot(c: Context) = File(c.cacheDir, "conver")

    fun run(c: Context, job: Job) {
        val work = File(tempRoot(c), job.id).apply { mkdirs() }
        try {
            val produced: List<File> = when (job.kind) {
                JobKind.MergeVideo -> mergeVideo(c, job, work)
                JobKind.MergeAudio -> mergeAudio(c, job, work)
                JobKind.ImagesToGif -> imagesToGif(c, job, work)
                JobKind.ImagesToPdf -> imagesToPdf(c, job, work)
                else -> when (job.cat) {
                    Category.Video -> video(c, job, work)
                    Category.Audio -> audio(c, job, work)
                    Category.Image -> image(c, job, work)
                    Category.Document -> document(c, job, work)
                }
            }
            if (produced.isEmpty()) throw ConvertException("Движок не создал файл")
            for (f in produced) verify(f, job)
            for (f in produced) {
                if (job.canceled) throw InterruptedException()
                val suffix = f.nameWithoutExtension.removePrefix("out")
                val name = applyPattern(job.pattern, job.inputs[0].base, job.format) + suffix + "." + f.extension
                val uri = Saver.save(c, f, name, job.cat)
                job.outputs += uri; job.outputNames += name; job.outSize += f.length()
            }
        } finally { work.deleteRecursively() }
    }

    fun applyPattern(p: String, name: String, fmt: String): String {
        var s = (p.ifBlank { "{name}" }).replace("{name}", name).replace("{fmt}", fmt.uppercase())
            .replace("{date}", java.text.SimpleDateFormat("yyyy-MM-dd", java.util.Locale.ROOT).format(java.util.Date()))
            .replace("{time}", java.text.SimpleDateFormat("HH-mm-ss", java.util.Locale.ROOT).format(java.util.Date()))
        for (ch in "\\/:*?\"<>|") s = s.replace(ch, '_')
        return s.trim().ifEmpty { name }
    }

    /** "saf:" parameter that FFmpeg can read straight from the content Uri (no copying of big files) */
    fun param(c: Context, f: InFile): String = if (f.uri.scheme == "file") f.uri.path!! else FFmpegKitConfig.getSafParameterForRead(c, f.uri)

    fun probe(c: Context, f: InFile): MediaInfo? = try { Probe.media(param(c, f), f.uri.toString() + f.size) } catch (e: Exception) { null }

    // ---------- FFmpeg runner with progress and cancel ----------
    fun ff(job: Job, args: List<String>, total: Double) {
        if (job.canceled) throw InterruptedException()
        job.indeterminate = total <= 0
        val latch = CountDownLatch(1)
        val session = FFmpegKit.executeWithArgumentsAsync(args.toTypedArray(), { latch.countDown() }, null) { st ->
            if (total > 0) job.progress = (st.time.toDouble() / 1000.0 / total).coerceIn(0.0, 1.0)
            val sp = st.speed.toDouble(); if (sp > 0) job.speed = "скорость ${Fmt.n(Math.round(sp * 10) / 10.0)}×"
        }
        job.sessionId = session.sessionId
        latch.await()
        val rc = session.returnCode
        if (job.canceled || ReturnCode.isCancel(rc)) throw InterruptedException()
        if (!ReturnCode.isSuccess(rc)) throw ConvertException(ffError(session.output ?: ""))
    }

    fun ffError(e: String): String = when {
        "Invalid data found when processing input" in e -> "Файл повреждён или это не медиафайл"
        "No such file" in e -> "Файл не найден"
        "Permission denied" in e -> "Нет доступа к файлу"
        "No space left" in e -> "Нет места в памяти телефона"
        "Unknown encoder" in e || "Encoder not found" in e -> "Кодировщик не подключён"
        "matches no streams" in e || "does not contain any stream" in e -> "В файле нет нужной дорожки (видео или звука)"
        "Could not find tag for codec" in e || "codec not currently supported in container" in e -> "Этот кодек нельзя сохранить в выбранный формат"
        else -> e.lines().map { it.trim() }.filter { it.isNotEmpty() }.takeLast(3).joinToString(" ").takeLast(400)
    }

    private fun dur(mi: MediaInfo, start: Double, end: Double) = if (end > start && end > 0) end - start else if (start > 0) mi.duration - start else mi.duration

    private fun video(c: Context, job: Job, work: File): List<File> {
        val o = job.options as VideoOpt; val f = job.inputs[0]
        val mi = probe(c, f) ?: throw ConvertException("FFmpeg не может прочитать файл — он повреждён или формат неизвестен")
        val cont = Ff.containers[o.format] ?: throw ConvertException("Нет формата ${o.format}")
        val out = File(work, "out." + cont.fileExt)
        val d = dur(mi, o.trimStart, o.trimEnd)
        ff(job, Ff.videoArgs(job, o, param(c, f), mi, out, work, d), d)
        return work.listFiles { x -> x.name.startsWith("out") && x.extension == cont.fileExt }!!.sortedBy { it.name }
    }

    private fun audio(c: Context, job: Job, work: File): List<File> {
        val o = job.options as AudioOpt; val f = job.inputs[0]
        val mi = probe(c, f) ?: throw ConvertException("FFmpeg не может прочитать файл — он повреждён или формат неизвестен")
        val af = Ff.audioFormats[o.format] ?: throw ConvertException(if (o.format == "mid") "MIDI не поддерживается: это ноты, а не звук" else "Нельзя записать ${o.format.uppercase()}")
        val out = File(work, "out." + af.ext)
        val d = dur(mi, o.trimStart, o.trimEnd)
        ff(job, Ff.audioArgs(job, o, param(c, f), mi, out), d)
        return listOf(out)
    }

    private fun mergeVideo(c: Context, job: Job, work: File): List<File> {
        val o = job.options as VideoOpt
        val infos = job.inputs.map { probe(c, it) ?: throw ConvertException("Не читается: ${it.name}") }
        val out = File(work, "out." + (Ff.containers[o.format]?.fileExt ?: "mp4"))
        ff(job, Ff.mergeVideoArgs(job, o, job.inputs.map { param(c, it) }, infos, out), infos.sumOf { it.duration })
        return listOf(out)
    }

    private fun mergeAudio(c: Context, job: Job, work: File): List<File> {
        val o = job.options as AudioOpt
        val infos = job.inputs.map { probe(c, it) ?: throw ConvertException("Не читается: ${it.name}") }
        val out = File(work, "out." + (Ff.audioFormats[o.format]?.ext ?: "mp3"))
        ff(job, Ff.mergeAudioArgs(job, o, job.inputs.map { param(c, it) }, infos, out), infos.sumOf { it.duration })
        return listOf(out)
    }

    // ---------- images ----------
    /** Decodes formats FFmpeg can't (HEIC, AVIF, DNG, …) with Android's decoder into a temp PNG; returns an FFmpeg input. */
    fun imageInput(c: Context, f: InFile, work: File, idx: Int = 0): String {
        val e = f.ext
        val p = param(c, f)
        val ffOk = e !in setOf("heic", "heif", "dng", "avif") && Probe.media(p, f.uri.toString() + f.size)?.hasVideo == true
        if (ffOk) return p
        val bmp = decodeBitmap(c, f.uri) ?: throw ConvertException("Не удалось прочитать ${e.uppercase()}" + if (e in setOf("heic", "heif") && Build.VERSION.SDK_INT < 28) " (нужен Android 9+)" else if (e == "avif" && Build.VERSION.SDK_INT < 31) " (нужен Android 12+)" else "")
        val png = File(work, "dec$idx.png"); png.outputStream().use { bmp.compress(Bitmap.CompressFormat.PNG, 100, it) }; bmp.recycle()
        return png.absolutePath
    }

    fun decodeBitmap(c: Context, uri: Uri): Bitmap? = try {
        if (Build.VERSION.SDK_INT >= 28) {
            val src = if (uri.scheme == "file") ImageDecoder.createSource(File(uri.path!!)) else ImageDecoder.createSource(c.contentResolver, uri)
            ImageDecoder.decodeBitmap(src) { d, info, _ -> d.allocator = ImageDecoder.ALLOCATOR_SOFTWARE; val m = maxOf(info.size.width, info.size.height); if (m > 8000) d.setTargetSampleSize((m / 8000) + 1) }
        } else c.contentResolver.openInputStream(uri)?.use { BitmapFactory.decodeStream(it) }
    } catch (e: Exception) { null }

    private fun cornerColor(path: String): String? {
        val bmp = (if (path.startsWith("saf:")) null else BitmapFactory.decodeFile(path, BitmapFactory.Options().apply { inSampleSize = 4 })) ?: return null
        val px = bmp.getPixel(0, 0); bmp.recycle()
        return String.format("#%06X", px and 0xFFFFFF)
    }

    private fun image(c: Context, job: Job, work: File): List<File> {
        val o = job.options as ImageOpt; val f = job.inputs[0]
        job.indeterminate = true
        if (o.format == "pdf") { return imagesToPdf(c, job, work) }
        var input = imageInput(c, f, work)
        var key: String? = null
        if (o.background != "keep") {
            if (input.startsWith("saf:")) { val png = File(work, "src.png"); ff(job, listOf("-y", "-i", input, "-frames:v", "1", png.absolutePath), 0.0); input = png.absolutePath }
            key = cornerColor(input)
        }
        if (o.format == "heic") {
            if (Build.VERSION.SDK_INT < 28) throw ConvertException("HEIC можно сохранять на Android 9 и новее")
            val png = File(work, "pre.png")
            ff(job, Ff.imageArgs(o.copy(format = "png"), input, png, key), 0.0)
            val bmp = BitmapFactory.decodeFile(png.absolutePath) ?: throw ConvertException("Промежуточный файл не читается")
            val out = File(work, "out.heic")
            try {
                val w = HeifWriter.Builder(out.absolutePath, bmp.width, bmp.height, HeifWriter.INPUT_MODE_BITMAP).setQuality(o.quality.coerceIn(1, 100)).build()
                w.start(); w.addBitmap(bmp); w.stop(15000); w.close()
            } catch (e: Exception) { throw ConvertException("В телефоне нет кодировщика HEIC (HEVC): ${e.message}") }
            bmp.recycle()
            return listOf(out)
        }
        val fmt = Ff.imageFormats[o.format] ?: throw ConvertException("Нельзя записать ${o.format.uppercase()}")
        val out = File(work, "out." + fmt.ext)
        ff(job, Ff.imageArgs(o, input, out, key), 0.0)
        if (o.dpi > 0 && o.format in setOf("jpg", "png")) Docs.setDpi(out, o.dpi)
        return listOf(out)
    }

    /** all inputs → PNG files of the same kind */
    private fun decodeAll(c: Context, job: Job, work: File): List<File> = job.inputs.mapIndexed { i, f ->
        if (job.canceled) throw InterruptedException()
        val inp = imageInput(c, f, work, i)
        val png = File(work, "img%03d.png".format(i))
        ff(job, listOf("-hide_banner", "-y", "-i", inp, "-frames:v", "1", "-update", "1", png.absolutePath), 0.0)
        job.progress = (i + 1.0) / job.inputs.size / 2
        png
    }

    private fun imagesToGif(c: Context, job: Job, work: File): List<File> {
        val o = job.options as ImageOpt
        val pngs = decodeAll(c, job, work)
        val b = BitmapFactory.Options().apply { inJustDecodeBounds = true }; BitmapFactory.decodeFile(pngs[0].absolutePath, b)
        var w = if (o.width > 0) o.width else minOf(b.outWidth, 800); var h = if (o.height > 0) o.height else (w * b.outHeight.toDouble() / b.outWidth).toInt()
        w = w / 2 * 2; h = h / 2 * 2
        val out = File(work, "out.gif")
        ff(job, Ff.gifFromImages(o, pngs, w, h, out, work), 0.0)
        return listOf(out)
    }

    private fun imagesToPdf(c: Context, job: Job, work: File): List<File> {
        val o = job.options
        val pngs = decodeAll(c, job, work)
        val out = File(work, "out.pdf")
        Docs.imagesToPdf(pngs, out, (o as? ImageOpt)?.dpi ?: (o as? DocOpt)?.dpi ?: 150, job)
        return listOf(out)
    }

    private fun document(c: Context, job: Job, work: File): List<File> {
        val o = job.options as DocOpt; val f = job.inputs[0]
        job.indeterminate = false
        val src = f.ext
        return when {
            src == "pdf" && o.format in setOf("png", "jpg") -> Docs.pdfToImages(c, f.uri, work, o.format, o.dpi, job)
            src == "txt" && o.format == "pdf" -> { val out = File(work, "out.pdf"); Docs.txtToPdf(c, f.uri, out, job); listOf(out) }
            src in Formats.ImageIn && o.format == "pdf" -> imagesToPdf(c, job, work)
            else -> throw ConvertException("${src.uppercase()} → ${o.format.uppercase()} на телефоне не поддерживается. Word, Excel, PowerPoint и электронные книги конвертирует CONVER для Windows.")
        }
    }

    // ---------- integrity check ----------
    fun verify(f: File, job: Job) {
        if (!f.exists() || f.length() == 0L) throw ConvertException("Результат пустой")
        val ext = f.extension.lowercase()
        when {
            ext == "pdf" -> { val h = ByteArray(4); f.inputStream().use { it.read(h) }; if (String(h) != "%PDF") throw ConvertException("Проверка не пройдена: это не PDF") }
            ext == "heic" -> { val b = BitmapFactory.Options().apply { inJustDecodeBounds = true }; BitmapFactory.decodeFile(f.absolutePath, b); if (Build.VERSION.SDK_INT >= 28 && b.outWidth <= 0) throw ConvertException("Проверка не пройдена: HEIC не читается") }
            else -> {
                val mi = Probe.media(f.absolutePath, f.absolutePath + f.length() + System.nanoTime()) ?: throw ConvertException("Проверка не пройдена: результат не читается")
                val wantVideo = (job.cat == Category.Video && job.kind != JobKind.ExtractAudio) || job.cat == Category.Image || job.cat == Category.Document || job.kind == JobKind.ImagesToGif
                if (wantVideo && !mi.hasVideo) throw ConvertException("Проверка не пройдена: нет изображения")
                if (!wantVideo && !mi.hasAudio) throw ConvertException("Проверка не пройдена: нет звука")
            }
        }
    }
}

/** Saves results into Download/CONVER/<section> (or a folder the user picked). */
object Saver {
    fun mime(ext: String) = when (ext.lowercase()) {
        "mp4", "m4v" -> "video/mp4"; "mkv" -> "video/x-matroska"; "webm" -> "video/webm"; "avi", "divx" -> "video/x-msvideo"; "mov" -> "video/quicktime"; "3gp" -> "video/3gpp"
        "wmv" -> "video/x-ms-wmv"; "asf" -> "video/x-ms-asf"; "flv" -> "video/x-flv"; "ts", "mts", "m2ts" -> "video/mp2t"; "mpeg", "mpg", "vob" -> "video/mpeg"; "ogv" -> "video/ogg"; "mxf" -> "application/mxf"
        "mp3" -> "audio/mpeg"; "wav" -> "audio/wav"; "flac" -> "audio/flac"; "aac" -> "audio/aac"; "m4a" -> "audio/mp4"; "wma" -> "audio/x-ms-wma"; "ogg" -> "audio/ogg"; "opus" -> "audio/opus"
        "aiff" -> "audio/aiff"; "amr" -> "audio/amr"; "ac3" -> "audio/ac3"; "dts" -> "audio/vnd.dts"; "wv" -> "audio/x-wavpack"; "tta" -> "audio/x-tta"; "caf" -> "audio/x-caf"
        "jpg" -> "image/jpeg"; "png" -> "image/png"; "webp" -> "image/webp"; "bmp" -> "image/bmp"; "gif" -> "image/gif"; "tiff" -> "image/tiff"; "ico" -> "image/x-icon"
        "tga" -> "image/x-tga"; "jp2" -> "image/jp2"; "avif" -> "image/avif"; "heic" -> "image/heic"; "pdf" -> "application/pdf"; "txt" -> "text/plain"
        else -> "application/octet-stream"
    }
    fun sub(cat: Category) = when (cat) { Category.Video -> "Видео"; Category.Audio -> "Аудио"; Category.Image -> "Фото"; Category.Document -> "Документы" }

    fun save(c: Context, f: File, name: String, cat: Category): Uri {
        val tree = Store.outTree()
        if (tree != null) {
            val dir = DocumentFile.fromTreeUri(c, tree)
            if (dir != null && dir.canWrite()) {
                val doc = dir.createFile(mime(f.extension), name) ?: throw ConvertException("Нет доступа к выбранной папке")
                c.contentResolver.openOutputStream(doc.uri)?.use { o -> f.inputStream().use { it.copyTo(o) } }
                return doc.uri
            }
        }
        if (Build.VERSION.SDK_INT >= 29) {
            val cv = ContentValues().apply {
                put(MediaStore.MediaColumns.DISPLAY_NAME, name); put(MediaStore.MediaColumns.MIME_TYPE, mime(f.extension))
                put(MediaStore.MediaColumns.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/CONVER/" + sub(cat)); put(MediaStore.MediaColumns.IS_PENDING, 1)
            }
            val uri = c.contentResolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, cv) ?: throw ConvertException("Не удалось сохранить в «Загрузки»")
            try {
                c.contentResolver.openOutputStream(uri)?.use { o -> f.inputStream().use { it.copyTo(o) } } ?: throw ConvertException("Не удалось записать файл")
                c.contentResolver.update(uri, ContentValues().apply { put(MediaStore.MediaColumns.IS_PENDING, 0) }, null, null)
            } catch (e: Exception) { c.contentResolver.delete(uri, null, null); throw e }
            return uri
        }
        @Suppress("DEPRECATION")
        val dir = File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), "CONVER/" + sub(cat)).apply { mkdirs() }
        var dest = File(dir, name); var k = 2
        while (dest.exists()) dest = File(dir, name.substringBeforeLast('.') + " ($k)." + name.substringAfterLast('.')).also { k++ }
        f.copyTo(dest)
        android.media.MediaScannerConnection.scanFile(c, arrayOf(dest.absolutePath), null, null)
        return Uri.fromFile(dest)
    }
}
