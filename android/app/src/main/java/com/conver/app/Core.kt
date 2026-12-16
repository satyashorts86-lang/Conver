package com.conver.app

import android.content.Context
import android.net.Uri
import android.provider.OpenableColumns
import java.util.Locale

enum class Category(val title: String) { Video("Видео"), Audio("Аудио"), Image("Фото"), Document("Документы") }

/** A format: what CONVER really reads and writes on Android, with which engine. */
data class FormatInfo(val ext: String, val name: String, val cat: Category, val read: Boolean, val write: Boolean, val note: String? = null) {
    val label get() = if (note == null) name else "$name — $note"
}

object Formats {
    private fun v(e: String, n: String, w: Boolean = true, note: String? = null) = FormatInfo(e, n, Category.Video, true, w, note)
    private fun a(e: String, n: String, w: Boolean = true, note: String? = null) = FormatInfo(e, n, Category.Audio, true, w, note)
    private fun i(e: String, n: String, r: Boolean = true, w: Boolean = true, note: String? = null) = FormatInfo(e, n, Category.Image, r, w, note)
    private fun d(e: String, n: String, r: Boolean, w: Boolean, note: String? = null) = FormatInfo(e, n, Category.Document, r, w, note)
    val all = listOf(
        v("mp4", "MP4"), v("mkv", "MKV"), v("avi", "AVI"), v("mov", "MOV"), v("wmv", "WMV"), v("flv", "FLV"), v("webm", "WebM"), v("mpeg", "MPEG"), v("mpg", "MPG"),
        v("m4v", "M4V"), v("3gp", "3GP"), v("ts", "TS"), v("mts", "MTS"), v("m2ts", "M2TS"), v("vob", "VOB"), v("ogv", "OGV"), v("asf", "ASF"),
        v("divx", "DivX", note = "AVI с MPEG-4"), v("xvid", "Xvid", note = "AVI с Xvid"), v("mxf", "MXF"), v("gif", "GIF", note = "анимация"), v("apng", "APNG", note = "анимированный PNG"),
        v("rmvb", "RMVB", false, "только чтение"), v("f4v", "F4V", false, "только чтение"),
        a("mp3", "MP3"), a("wav", "WAV"), a("flac", "FLAC", note = "без потерь"), a("aac", "AAC"), a("m4a", "M4A"), a("wma", "WMA"), a("ogg", "OGG Vorbis"), a("opus", "OPUS"),
        a("aiff", "AIFF", note = "без потерь"), a("alac", "ALAC", note = "без потерь, файл .m4a"), a("amr", "AMR", note = "8 кГц моно"), a("ac3", "AC3"), a("dts", "DTS"),
        a("wv", "WavPack", note = "без потерь"), a("tta", "TTA", note = "без потерь"), a("caf", "CAF"), a("ape", "APE", false, "только чтение"),
        FormatInfo("mid", "MIDI", Category.Audio, false, false, "не поддерживается: MIDI — ноты, а не звук"),
        i("jpg", "JPG"), i("png", "PNG"), i("webp", "WEBP"), i("bmp", "BMP"), i("gif", "GIF"), i("tiff", "TIFF"), i("ico", "ICO", note = "значок до 256×256"),
        i("tga", "TGA"), i("jp2", "JP2 (JPEG 2000)"), i("avif", "AVIF"), i("heic", "HEIC", note = "нужен Android 9+ с кодеком HEVC"),
        i("psd", "PSD", w = false, note = "только чтение"), i("dng", "RAW DNG", w = false, note = "только чтение"), i("dds", "DDS", w = false, note = "только чтение"),
        i("pdf", "PDF", r = false, note = "собрать PDF из изображений"),
        d("pdf", "PDF", true, true), d("png", "PNG (страницы PDF)", false, true), d("jpg", "JPG (страницы PDF)", false, true), d("txt", "TXT", true, false),
    )
    val ImageIn = setOf("jpg", "jpeg", "jfif", "png", "webp", "bmp", "gif", "tif", "tiff", "ico", "tga", "jp2", "j2k", "avif", "heic", "heif", "psd", "dng", "dds", "pcx", "ppm", "pgm", "pbm", "exr", "jxl")
    val VideoIn = setOf("mp4", "mkv", "avi", "mov", "wmv", "flv", "webm", "mpeg", "mpg", "mpe", "m4v", "3gp", "3g2", "ts", "mts", "m2ts", "m2t", "vob", "ogv", "ogm", "asf", "divx", "xvid", "mxf", "rmvb", "rm", "f4v", "dv", "qt", "y4m", "nut", "apng")
    val AudioIn = setOf("mp3", "wav", "flac", "aac", "m4a", "wma", "ogg", "oga", "opus", "aiff", "aif", "aifc", "alac", "amr", "ac3", "eac3", "dts", "wv", "tta", "caf", "ape", "mka", "mp2", "spx", "au", "w64", "m4b", "3ga", "weba", "mpc")
    val DocIn = setOf("pdf", "txt")

    fun outputs(c: Category) = all.filter { it.cat == c && it.write }
    fun ext(name: String) = name.substringAfterLast('.', "").lowercase(Locale.ROOT)

    /** auto-detect category from the name and the MIME type */
    fun detect(name: String, mime: String?): Category? {
        val e = ext(name)
        return when {
            e in DocIn || mime == "application/pdf" || mime == "text/plain" -> Category.Document
            e in ImageIn || mime?.startsWith("image/") == true -> Category.Image
            e in AudioIn || mime?.startsWith("audio/") == true -> Category.Audio
            e in VideoIn || mime?.startsWith("video/") == true -> Category.Video
            else -> null
        }
    }
}

/** A file the user picked (SAF uri). */
data class InFile(val uri: Uri, val name: String, val size: Long, val mime: String?) {
    val ext get() = Formats.ext(name)
    val base get() = name.substringBeforeLast('.')
    companion object {
        fun from(c: Context, uri: Uri): InFile {
            var name = uri.lastPathSegment?.substringAfterLast('/') ?: "file"; var size = 0L
            try { c.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use { if (it.moveToFirst()) { name = it.getString(0) ?: name; size = it.getLong(1) } } } catch (_: Exception) { }
            if (uri.scheme == "file") { val f = java.io.File(uri.path ?: ""); name = f.name; size = f.length() }
            return InFile(uri, name, size, try { c.contentResolver.getType(uri) } catch (_: Exception) { null })
        }
    }
}

enum class QualityMode { Quality, Bitrate, TargetSize }

data class VideoOpt(
    var format: String = "mp4", var codec: String = "auto", var hardware: String = "cpu", var mode: QualityMode = QualityMode.Quality,
    var quality: Int = 70, var bitrateKbps: Int = 4000, var targetMb: Double = 50.0, var speed: String = "fast",
    var width: Int = 0, var height: Int = 0, var fps: Double = 0.0, var aspect: String = "keep", var aspectFit: Int = 0,
    var trimStart: Double = 0.0, var trimEnd: Double = 0.0, var splitMinutes: Double = 0.0,
    var audio: String = "auto", var audioBitrate: Int = 192, var normalize: Boolean = false,
    var rotate: Int = 0, var flipH: Boolean = false, var flipV: Boolean = false,
    var watermarkText: String = "", var watermarkPos: String = "br", var watermarkOpacity: Int = 70, var watermarkSize: Int = 5,
    var threads: Int = 0, var copyAudioIfPossible: Boolean = true,
)
data class AudioOpt(
    var format: String = "mp3", var bitrate: Int = 192, var sampleRate: Int = 0, var channels: Int = 0, var bitDepth: Int = 0,
    var normalize: Boolean = false, var trimStart: Double = 0.0, var trimEnd: Double = 0.0, var copyIfPossible: Boolean = true, var threads: Int = 0,
)
data class ImageOpt(
    var format: String = "jpg", var width: Int = 0, var height: Int = 0, var scalePercent: Int = 0, var keepAspect: Boolean = true, var quality: Int = 90,
    var rotate: Int = 0, var flipH: Boolean = false, var flipV: Boolean = false, var gray: Boolean = false, var dpi: Int = 0, var strip: Boolean = false,
    var background: String = "keep", var backgroundColor: String = "#FFFFFF", var backgroundFuzz: Int = 12, var gifDelay: Int = 500, var maxSide: Int = 0,
)
data class DocOpt(var format: String = "pdf", var dpi: Int = 150)

object Fmt {
    fun time(s: Double): String {
        if (s <= 0 || s.isNaN()) return "0:00"
        val t = s.toLong(); val h = t / 3600; val m = (t % 3600) / 60; val sec = t % 60
        return if (h > 0) String.format(Locale.ROOT, "%d:%02d:%02d", h, m, sec) else String.format(Locale.ROOT, "%d:%02d", m, sec)
    }
    fun size(b: Long): String = when {
        b <= 0 -> "—"; b < 1024L * 1024 -> String.format(Locale.ROOT, "%.0f КБ", b / 1024.0)
        b < 1024L * 1024 * 1024 -> String.format(Locale.ROOT, "%.1f МБ", b / 1048576.0)
        else -> String.format(Locale.ROOT, "%.2f ГБ", b / 1073741824.0)
    }
    fun n(d: Double) = if (d == d.toLong().toDouble()) d.toLong().toString() else String.format(Locale.ROOT, "%.3f", d).trimEnd('0').trimEnd('.')
    fun parseTime(s: String): Double {
        if (s.isBlank()) return 0.0
        var t = 0.0; for (p in s.trim().replace(',', '.').split(':')) t = t * 60 + (p.toDoubleOrNull() ?: 0.0); return t
    }
}

class ConvertException(msg: String) : Exception(msg)
