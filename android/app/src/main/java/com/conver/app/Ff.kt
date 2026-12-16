package com.conver.app

import java.io.File
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/** FFmpeg command lines (same logic as the Windows version, which is covered by 398 tests). */
object Ff {
    data class Container(val muxer: String, val defVideo: String, val defAudio: String?, val video: List<String>, val audio: List<String>, val fileExt: String)
    val containers = mapOf(
        "mp4" to Container("mp4", "h264", "aac", listOf("h264", "hevc", "av1", "vp9", "mpeg4", "mpeg2"), listOf("aac", "mp3", "ac3", "opus", "flac", "alac"), "mp4"),
        "m4v" to Container("mp4", "h264", "aac", listOf("h264", "hevc", "mpeg4"), listOf("aac", "ac3", "alac"), "m4v"),
        "mov" to Container("mov", "h264", "aac", listOf("h264", "hevc", "prores", "dnxhd", "mpeg4", "mpeg2", "av1"), listOf("aac", "pcm_s16le", "pcm_s24le", "alac", "mp3", "ac3"), "mov"),
        "mkv" to Container("matroska", "h264", "aac", listOf("h264", "hevc", "av1", "vp8", "vp9", "mpeg2", "mpeg4", "prores", "dnxhd", "theora", "wmv"), listOf("*"), "mkv"),
        "avi" to Container("avi", "mpeg4", "mp3", listOf("mpeg4", "h264", "mpeg2"), listOf("mp3", "ac3", "pcm_s16le"), "avi"),
        "divx" to Container("avi", "mpeg4", "mp3", listOf("mpeg4"), listOf("mp3", "ac3"), "divx"),
        "xvid" to Container("avi", "mpeg4", "mp3", listOf("mpeg4"), listOf("mp3", "ac3"), "avi"),
        "wmv" to Container("asf", "wmv", "wmav2", listOf("wmv"), listOf("wmav2"), "wmv"),
        "asf" to Container("asf", "wmv", "wmav2", listOf("wmv", "mpeg4"), listOf("wmav2", "mp3"), "asf"),
        "flv" to Container("flv", "h264", "aac", listOf("h264"), listOf("aac", "mp3"), "flv"),
        "webm" to Container("webm", "vp9", "opus", listOf("vp9", "vp8", "av1"), listOf("opus", "vorbis"), "webm"),
        "mpeg" to Container("vob", "mpeg2", "mp2", listOf("mpeg2"), listOf("mp2", "ac3"), "mpeg"),
        "mpg" to Container("vob", "mpeg2", "mp2", listOf("mpeg2"), listOf("mp2", "ac3"), "mpg"),
        "vob" to Container("vob", "mpeg2", "ac3", listOf("mpeg2"), listOf("ac3", "mp2"), "vob"),
        "3gp" to Container("3gp", "h264", "aac", listOf("h264", "mpeg4"), listOf("aac", "amr_nb"), "3gp"),
        "ts" to Container("mpegts", "h264", "aac", listOf("h264", "hevc", "mpeg2"), listOf("aac", "ac3", "mp2", "mp3"), "ts"),
        "mts" to Container("mpegts", "h264", "ac3", listOf("h264", "hevc", "mpeg2"), listOf("ac3", "aac"), "mts"),
        "m2ts" to Container("mpegts", "h264", "ac3", listOf("h264", "hevc", "mpeg2"), listOf("ac3", "aac"), "m2ts"),
        "ogv" to Container("ogg", "theora", "vorbis", listOf("theora"), listOf("vorbis", "opus"), "ogv"),
        "mxf" to Container("mxf", "mpeg2", "pcm_s16le", listOf("mpeg2", "dnxhd"), listOf("pcm_s16le"), "mxf"),
        "gif" to Container("gif", "gif", null, listOf("gif"), emptyList(), "gif"),
        "apng" to Container("apng", "apng", null, listOf("apng"), emptyList(), "png"),
    )
    val videoCodecs = listOf("auto" to "Авто (лучший для формата)", "h264" to "H.264 / AVC", "hevc" to "H.265 / HEVC", "av1" to "AV1 (медленно на телефоне)", "vp8" to "VP8", "vp9" to "VP9",
        "mpeg2" to "MPEG-2", "mpeg4" to "MPEG-4 (DivX/Xvid)", "prores" to "Apple ProRes", "dnxhd" to "DNxHD/DNxHR", "wmv" to "WMV", "theora" to "Theora", "copy" to "Без перекодирования (быстро)")

    @Volatile var encoders: Set<String> = emptySet()
    private fun encoder(codec: String, hw: String): String {
        if (hw == "gpu") { val m = codec + "_mediacodec"; if (m in encoders) return m }
        return when (codec) {
            "h264" -> "libx264"; "hevc" -> "libx265"; "av1" -> "libaom-av1"; "vp8" -> "libvpx"; "vp9" -> "libvpx-vp9"; "mpeg2" -> "mpeg2video"
            "mpeg4" -> if ("libxvid" in encoders) "libxvid" else "mpeg4"; "prores" -> "prores_ks"; "dnxhd" -> "dnxhd"; "wmv" -> "wmv2"; "theora" -> "libtheora"; else -> "libx264"
        }
    }
    private fun crf264(q: Int) = (34 - q * 0.19).roundToInt()

    private fun quality(a: MutableList<String>, enc: String, o: VideoOpt, dur: Double, audioK: Int) {
        val q = o.quality.coerceIn(0, 100)
        var vk = o.bitrateKbps.toLong()
        if (o.mode == QualityMode.TargetSize && dur > 0) vk = max(80, (o.targetMb * 8192 / dur * 0.97).toLong() - audioK)
        when (enc) {
            "prores_ks" -> { a += listOf("-profile:v", if (q >= 85) "3" else if (q >= 55) "2" else if (q >= 30) "1" else "0"); return }
            "dnxhd" -> { a += listOf("-profile:v", if (q >= 80) "dnxhr_hq" else if (q >= 45) "dnxhr_sq" else "dnxhr_lb"); return }
        }
        if (o.mode != QualityMode.Quality || enc.endsWith("_mediacodec")) {
            if (o.mode == QualityMode.Quality) vk = (2000 + q * 80).toLong()
            a += listOf("-b:v", "${vk}k", "-maxrate", "${vk * 3 / 2}k", "-bufsize", "${vk * 2}k"); return
        }
        val crf = crf264(q)
        when (enc) {
            "libx264" -> a += listOf("-crf", "$crf")
            "libx265" -> a += listOf("-crf", "${crf + 4}")
            "libaom-av1" -> a += listOf("-crf", "${(50 - q * 0.3).roundToInt()}", "-b:v", "0")
            "libvpx" -> a += listOf("-crf", "${(50 - q * 0.33).roundToInt()}", "-b:v", "20M")
            "libvpx-vp9" -> a += listOf("-crf", "${(50 - q * 0.33).roundToInt()}", "-b:v", "0")
            "libtheora" -> a += listOf("-q:v", "${(q / 10.0).roundToInt().coerceIn(0, 10)}")
            else -> a += listOf("-q:v", "${(2 + (100 - q) * 0.12).roundToInt().coerceIn(1, 31)}")
        }
    }
    private fun speed(a: MutableList<String>, enc: String, sp: String) {
        val s = when (sp) { "fastest" -> 0; "fast" -> 1; "slow" -> 3; "slowest" -> 4; else -> 2 }
        when (enc) {
            "libx264", "libx265" -> a += listOf("-preset", listOf("ultrafast", "veryfast", "fast", "medium", "slow")[s])
            "libaom-av1" -> a += listOf("-cpu-used", listOf("8", "7", "6", "5", "4")[s], "-row-mt", "1")
            "libvpx", "libvpx-vp9" -> { a += listOf("-deadline", "good", "-cpu-used", listOf("8", "5", "4", "2", "1")[s]); if (enc == "libvpx-vp9") a += listOf("-row-mt", "1") }
        }
    }

    fun fontFile(): String? = listOf("/system/fonts/Roboto-Bold.ttf", "/system/fonts/Roboto-Regular.ttf", "/system/fonts/NotoSans-Regular.ttf", "/system/fonts/DroidSans.ttf").firstOrNull { File(it).exists() }
    private fun fpath(p: String) = "'" + p.replace("\\", "/").replace(":", "\\:").replace("'", "\\'") + "'"
    private fun ratio(s: String): Double { val p = s.split(':'); return if (p.size == 2) (p[0].toDoubleOrNull() ?: 0.0) / (p[1].toDoubleOrNull() ?: 1.0) else 0.0 }
    private fun pos(p: String, w: String, h: String) = when (p) { "tl" -> "w*0.03" to "h*0.03"; "tr" -> "w-$w-w*0.03" to "h*0.03"; "bl" -> "w*0.03" to "h-$h-h*0.03"; "c" -> "(w-$w)/2" to "(h-$h)/2"; else -> "w-$w-w*0.03" to "h-$h-h*0.03" }

    fun videoFilters(o: VideoOpt, mi: MediaInfo?, work: File, forGif: Boolean = false): List<String> {
        val f = mutableListOf<String>()
        when (o.rotate) { 90 -> f += "transpose=1"; 180 -> f += "hflip,vflip"; 270 -> f += "transpose=2" }
        if (o.flipH) f += "hflip"; if (o.flipV) f += "vflip"
        val r = ratio(o.aspect)
        if (r > 0) {
            val R = Fmt.n(r)
            f += when (o.aspectFit) {
                1 -> "crop=trunc(min(iw\\,ih*$R)/2)*2:trunc(min(ih\\,iw/$R)/2)*2"
                2 -> "scale=trunc(ih*$R/2)*2:ih"
                else -> "pad=trunc(max(iw\\,ih*$R)/2)*2:trunc(max(ih\\,iw/$R)/2)*2:(ow-iw)/2:(oh-ih)/2:black"
            }; f += "setsar=1"
        }
        var w = o.width; val h = o.height
        if (forGif && w == 0 && h == 0) w = min(480, mi?.width ?: 480)
        when {
            w > 0 && h > 0 -> { f += "scale=$w:$h:force_original_aspect_ratio=decrease:flags=lanczos"; f += "pad=$w:$h:(ow-iw)/2:(oh-ih)/2:black"; f += "setsar=1" }
            h > 0 -> f += "scale=-2:$h:flags=lanczos"
            w > 0 -> f += "scale=$w:-2:flags=lanczos"
        }
        var fps = o.fps; if (forGif && fps <= 0) fps = min(15.0, if ((mi?.fps ?: 0.0) > 0) mi!!.fps else 15.0)
        if (fps > 0) f += "fps=" + Fmt.n(fps)
        val font = fontFile()
        if (o.watermarkText.isNotBlank() && font != null) {
            val tf = File(work, "wm.txt"); tf.writeText(o.watermarkText)
            val (x, y) = pos(o.watermarkPos, "tw", "th")
            f += "drawtext=fontfile=${fpath(font)}:textfile=${fpath(tf.absolutePath)}:fontsize=h*${o.watermarkSize.coerceIn(1, 30)}/100:fontcolor=white@${Fmt.n(o.watermarkOpacity / 100.0)}:shadowcolor=black@0.5:shadowx=2:shadowy=2:x=$x:y=$y"
        }
        return f
    }

    private val srcKey = mapOf("aac" to "aac", "mp3" to "mp3", "ac3" to "ac3", "opus" to "opus", "vorbis" to "vorbis", "flac" to "flac", "alac" to "alac", "mp2" to "mp2", "wmav2" to "wmav2", "pcm_s16le" to "pcm_s16le", "amr_nb" to "amr_nb")

    fun audioEncoder(codec: String, kbps: Int, bitDepth: Int, mi: MediaInfo?): Pair<String, List<String>> {
        val x = mutableListOf<String>(); val hi = bitDepth >= 24 || (bitDepth == 0 && (mi?.bits ?: 0) > 16)
        return when (codec) {
            "mp3" -> { x += listOf("-b:a", "${kbps.coerceIn(32, 320)}k"); "libmp3lame" to x }
            "aac" -> { x += listOf("-b:a", "${kbps.coerceIn(32, 512)}k"); "aac" to x }
            "opus" -> { x += listOf("-b:a", "${kbps.coerceIn(16, 510)}k"); "libopus" to x }
            "vorbis" -> { x += listOf("-b:a", "${kbps.coerceIn(48, 500)}k"); "libvorbis" to x }
            "ac3" -> { x += listOf("-b:a", "${kbps.coerceIn(96, 640)}k"); "ac3" to x }
            "mp2" -> { x += listOf("-b:a", "${kbps.coerceIn(64, 384)}k"); "mp2" to x }
            "wmav2" -> { x += listOf("-b:a", "${kbps.coerceIn(32, 320)}k"); "wmav2" to x }
            "amr_nb" -> { x += listOf("-ar", "8000", "-ac", "1", "-b:a", "12.2k"); "libopencore_amrnb" to x }
            "flac" -> { if (hi) x += listOf("-sample_fmt", "s32"); "flac" to x }
            "alac" -> { if (hi) x += listOf("-sample_fmt", "s32p"); "alac" to x }
            "pcm_s24le" -> "pcm_s24le" to x
            "pcm_s16le" -> (if (hi) "pcm_s24le" else "pcm_s16le") to x
            "pcm_s16be" -> (if (hi) "pcm_s24be" else "pcm_s16be") to x
            "dts" -> { x += listOf("-strict", "-2", "-b:a", "${(kbps * 4).coerceIn(320, 1509)}k"); "dca" to x }
            "wavpack" -> "wavpack" to x; "tta" -> "tta" to x
            else -> { x += listOf("-b:a", "${kbps}k"); "aac" to x }
        }
    }

    fun videoArgs(job: Job, o: VideoOpt, input: String, mi: MediaInfo?, out: File, work: File, dur: Double): List<String> {
        val a = mutableListOf("-hide_banner", "-y")
        if (o.trimStart > 0) a += listOf("-ss", Fmt.n(o.trimStart))
        a += listOf("-i", input)
        if (o.trimEnd > o.trimStart && o.trimEnd > 0) a += listOf("-t", Fmt.n(o.trimEnd - o.trimStart))
        val fmt = o.format
        val c = containers[fmt] ?: throw ConvertException("Неизвестный формат $fmt")
        if (fmt == "gif" || fmt == "apng") {
            val vf = videoFilters(o, mi, work, true).joinToString(",")
            if (fmt == "gif") a += listOf("-filter_complex", "[0:v]$vf,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4", "-loop", "0", "-f", "gif", out.absolutePath)
            else a += listOf("-vf", vf, "-plays", "0", "-c:v", "apng", "-f", "apng", out.absolutePath)
            return a
        }
        if (mi != null && !mi.hasVideo) throw ConvertException("В файле нет видео — используйте раздел «Аудио»")
        var codec = o.codec
        if (codec == "copy") a += listOf("-map", "0:v:0", "-c:v", "copy")
        else {
            if (codec == "auto" || codec !in c.video) { if (codec != "auto") job.note = "${codec.uppercase()} нельзя в ${fmt.uppercase()} — использую ${c.defVideo.uppercase()}"; codec = c.defVideo }
            val enc = encoder(codec, o.hardware)
            if (enc.endsWith("_mediacodec")) job.note = "аппаратный кодер телефона"
            val vf = videoFilters(o, mi, work)
            a += listOf("-map", "0:v:0"); if (vf.isNotEmpty()) a += listOf("-vf", vf.joinToString(","))
            a += listOf("-c:v", enc)
            quality(a, enc, o, dur, if (o.audio == "remove") 0 else o.audioBitrate)
            speed(a, enc, o.speed)
            a += listOf("-pix_fmt", when (enc) { "prores_ks" -> "yuv422p10le"; "dnxhd" -> "yuv422p"; "h264_mediacodec", "hevc_mediacodec" -> "nv12"; else -> "yuv420p" })
            if (enc.startsWith("mpeg4") || enc == "libxvid") { if (fmt == "divx") a += listOf("-vtag", "DIVX") else if (fmt == "xvid" || fmt == "avi") a += listOf("-vtag", "XVID") }
            if (enc == "libx265" && fmt in setOf("mp4", "mov", "m4v")) a += listOf("-tag:v", "hvc1")
            if (codec == "h264" && fmt == "3gp") a += listOf("-profile:v", "baseline", "-level", "3.1")
            if (enc == "mpeg2video") { a += listOf("-g", "15", "-bf", "2"); if (fmt == "mxf" && o.mode == QualityMode.Quality) a += listOf("-b:v", "25M", "-maxrate", "25M", "-minrate", "25M", "-bufsize", "4M") }
            if (o.threads > 0) a += listOf("-threads", "${o.threads}")
        }
        // audio
        if (o.audio == "remove" || (mi != null && !mi.hasAudio) || c.defAudio == null) a += "-an"
        else {
            a += listOf("-map", "0:a:0?")
            fun compat(k: String) = "*" in c.audio || k in c.audio
            val sk = mi?.acodec?.let { srcKey[it] }
            var want = o.audio
            if ((want == "copy" || (want == "auto" && o.copyAudioIfPossible && !o.normalize && sk in setOf("aac", "opus", "ac3", "mp3", "vorbis"))) && sk != null && compat(sk)) a += listOf("-c:a", "copy")
            else {
                if (want == "auto" || want == "copy" || !compat(want)) want = c.defAudio
                val (enc, extra) = audioEncoder(want, o.audioBitrate, 0, mi)
                a += listOf("-c:a", enc); a += extra
                if (o.normalize) a += listOf("-af", "loudnorm=I=-16:TP=-1.5:LRA=11")
                var ar = when (enc) { "libopus", "ac3", "mp2", "dca" -> 48000; "libopencore_amrnb" -> 8000; else -> 0 }
                if (fmt == "mxf") ar = 48000
                if (o.normalize && ar == 0) ar = if ((mi?.sampleRate ?: 0) in 1..96000) mi!!.sampleRate else 48000
                if (ar > 0 && "-ar" !in extra) a += listOf("-ar", "$ar")
                if (enc in setOf("libmp3lame", "mp2", "wmav2") && (mi?.channels ?: 0) > 2) a += listOf("-ac", "2")
            }
        }
        a += listOf("-map_metadata", "0", "-sn")
        if (fmt in setOf("mp4", "mov", "m4v")) a += listOf("-movflags", "+faststart")
        if (fmt == "m2ts") a += listOf("-mpegts_m2ts_mode", "1")
        if (o.splitMinutes > 0) {
            val seg = max(1.0, o.splitMinutes * 60)
            if (o.codec != "copy") a += listOf("-force_key_frames", "expr:gte(t,n_forced*${Fmt.n(seg)})")
            a += listOf("-f", "segment", "-segment_time", Fmt.n(seg), "-reset_timestamps", "1", "-segment_format", c.muxer, File(out.parentFile, out.nameWithoutExtension + "_часть%02d." + c.fileExt).absolutePath)
            return a
        }
        a += listOf("-f", c.muxer, out.absolutePath)
        return a
    }

    data class AudioFormat(val codec: String, val muxer: String, val ext: String, val lossless: Boolean)
    val audioFormats = mapOf(
        "mp3" to AudioFormat("mp3", "mp3", "mp3", false), "wav" to AudioFormat("pcm_s16le", "wav", "wav", true), "flac" to AudioFormat("flac", "flac", "flac", true),
        "aac" to AudioFormat("aac", "adts", "aac", false), "m4a" to AudioFormat("aac", "ipod", "m4a", false), "wma" to AudioFormat("wmav2", "asf", "wma", false),
        "ogg" to AudioFormat("vorbis", "ogg", "ogg", false), "opus" to AudioFormat("opus", "opus", "opus", false), "aiff" to AudioFormat("pcm_s16be", "aiff", "aiff", true),
        "alac" to AudioFormat("alac", "ipod", "m4a", true), "amr" to AudioFormat("amr_nb", "amr", "amr", false), "ac3" to AudioFormat("ac3", "ac3", "ac3", false),
        "dts" to AudioFormat("dts", "dts", "dts", false), "wv" to AudioFormat("wavpack", "wv", "wv", true), "tta" to AudioFormat("tta", "tta", "tta", true), "caf" to AudioFormat("alac", "caf", "caf", true))

    fun audioCore(a: MutableList<String>, job: Job, o: AudioOpt, af: AudioFormat, mi: MediaInfo?) {
        val sk = mi?.acodec?.let { srcKey[it] }
        val noProc = !o.normalize && o.sampleRate == 0 && o.channels == 0 && o.bitDepth == 0
        if (o.copyIfPossible && noProc && sk == af.codec && af.codec !in setOf("pcm_s16le", "pcm_s16be")) { a += listOf("-c:a", "copy"); job.note = "без перекодирования — качество 1:1"; return }
        if (af.lossless && mi?.acodec in setOf("mp3", "aac", "opus", "vorbis", "wmav2", "ac3")) job.note = "без потерь сохранит текущее качество, но не улучшит"
        val (enc, extra) = audioEncoder(af.codec, o.bitrate, o.bitDepth, mi)
        a += listOf("-c:a", enc); a += extra
        if (o.normalize) a += listOf("-af", "loudnorm=I=-16:TP=-1.5:LRA=11")
        var sr = o.sampleRate; val src = mi?.sampleRate ?: 0; val eff = { if (sr == 0) src else sr }
        if (enc == "libopus" && eff() !in setOf(48000, 24000, 16000, 12000, 8000)) sr = 48000
        if (enc in setOf("ac3", "dca", "mp2") && eff() !in setOf(48000, 44100, 32000)) sr = 48000
        if (enc in setOf("wmav2", "libmp3lame") && eff() > 48000) sr = 48000
        if (o.normalize && sr == 0) sr = if (src in 1..96000) src else 48000
        if (enc != "libopencore_amrnb" && sr > 0) a += listOf("-ar", "$sr")
        var ch = o.channels
        if (ch == 0 && (mi?.channels ?: 0) > 2 && enc in setOf("libmp3lame", "wmav2", "mp2")) ch = 2
        if (enc != "libopencore_amrnb" && ch > 0) a += listOf("-ac", "$ch")
        if (o.threads > 0) a += listOf("-threads", "${o.threads}")
    }

    fun audioArgs(job: Job, o: AudioOpt, input: String, mi: MediaInfo?, out: File): List<String> {
        val af = audioFormats[o.format] ?: throw ConvertException("Нельзя записать ${o.format.uppercase()}")
        if (mi != null && !mi.hasAudio) throw ConvertException("В файле нет звука")
        val a = mutableListOf("-hide_banner", "-y")
        if (o.trimStart > 0) a += listOf("-ss", Fmt.n(o.trimStart))
        a += listOf("-i", input)
        if (o.trimEnd > o.trimStart && o.trimEnd > 0) a += listOf("-t", Fmt.n(o.trimEnd - o.trimStart))
        a += listOf("-map", "0:a:0", "-vn", "-sn")
        audioCore(a, job, o, af, mi)
        a += listOf("-f", af.muxer, out.absolutePath)
        return a
    }

    fun mergeVideoArgs(job: Job, o: VideoOpt, inputs: List<String>, infos: List<MediaInfo>, out: File): List<String> {
        val c = containers[o.format]?.takeIf { o.format != "gif" && o.format != "apng" } ?: throw ConvertException("Для объединения выберите видеоформат")
        val first = infos.firstOrNull { it.hasVideo } ?: throw ConvertException("Нет видео для объединения")
        var W = if (o.width > 0) o.width else first.width; var H = if (o.height > 0) o.height else first.height
        if (o.width > 0 && o.height == 0) H = (o.width * first.height.toDouble() / first.width).roundToInt()
        if (o.height > 0 && o.width == 0) W = (o.height * first.width.toDouble() / first.height).roundToInt()
        W = W / 2 * 2; H = H / 2 * 2
        val fps = if (o.fps > 0) o.fps else if (first.fps > 0) min(first.fps, 60.0) else 30.0
        val a = mutableListOf("-hide_banner", "-y"); inputs.forEach { a += listOf("-i", it) }
        val audio = o.audio != "remove" && c.defAudio != null
        val nulls = HashMap<Int, Int>()
        if (audio) for (i in inputs.indices) if (!infos[i].hasAudio) { nulls[i] = inputs.size + nulls.size; a += listOf("-f", "lavfi", "-t", Fmt.n(max(0.1, infos[i].duration)), "-i", "anullsrc=r=48000:cl=stereo") }
        val fc = StringBuilder(); val cat = StringBuilder()
        for (i in inputs.indices) {
            fc.append("[$i:v:0]scale=$W:$H:force_original_aspect_ratio=decrease:flags=lanczos,pad=$W:$H:(ow-iw)/2:(oh-ih)/2:black,setsar=1,fps=${Fmt.n(fps)},format=yuv420p[v$i];"); cat.append("[v$i]")
            if (audio) { val s = nulls[i]?.let { "[$it:a]" } ?: "[$i:a:0]"; fc.append("${s}aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo[a$i];"); cat.append("[a$i]") }
        }
        fc.append(cat).append("concat=n=${inputs.size}:v=1:a=${if (audio) 1 else 0}[v]" + if (audio) "[a]" else "")
        a += listOf("-filter_complex", fc.toString(), "-map", "[v]"); if (audio) a += listOf("-map", "[a]")
        val codec = if (o.codec == "auto" || o.codec == "copy" || o.codec !in c.video) c.defVideo else o.codec
        val enc = encoder(codec, o.hardware)
        a += listOf("-c:v", enc); quality(a, enc, o, infos.sumOf { it.duration }, if (audio) o.audioBitrate else 0); speed(a, enc, o.speed)
        a += listOf("-pix_fmt", if (enc == "prores_ks") "yuv422p10le" else if (enc == "dnxhd") "yuv422p" else "yuv420p")
        if (audio) { val (ae, ex) = audioEncoder(c.defAudio!!, o.audioBitrate, 0, null); a += listOf("-c:a", ae); a += ex; if (ae != "libopencore_amrnb") a += listOf("-ar", "48000") }
        if (o.format in setOf("mp4", "mov", "m4v")) a += listOf("-movflags", "+faststart")
        a += listOf("-f", c.muxer, out.absolutePath)
        return a
    }

    fun mergeAudioArgs(job: Job, o: AudioOpt, inputs: List<String>, infos: List<MediaInfo>, out: File): List<String> {
        val af = audioFormats[o.format] ?: throw ConvertException("Нельзя записать ${o.format}")
        val a = mutableListOf("-hide_banner", "-y"); inputs.forEach { a += listOf("-i", it) }
        val sr = if (o.sampleRate > 0) o.sampleRate else infos.firstOrNull { it.sampleRate > 0 }?.sampleRate ?: 44100
        val fc = StringBuilder(); val cat = StringBuilder()
        for (i in inputs.indices) { if (!infos[i].hasAudio) throw ConvertException("Нет звука в файле №${i + 1}"); fc.append("[$i:a:0]aresample=$sr,aformat=sample_fmts=fltp:channel_layouts=stereo[a$i];"); cat.append("[a$i]") }
        fc.append(cat).append("concat=n=${inputs.size}:v=0:a=1[out]")
        a += listOf("-filter_complex", fc.toString(), "-map", "[out]")
        audioCore(a, job, o.copy(sampleRate = sr, copyIfPossible = false), af, null)
        a += listOf("-f", af.muxer, out.absolutePath)
        return a
    }

    // ---------- images through FFmpeg ----------
    data class ImgFmt(val codec: String, val ext: String, val muxer: String)
    val imageFormats = mapOf(
        "jpg" to ImgFmt("mjpeg", "jpg", "image2"), "png" to ImgFmt("png", "png", "image2"), "webp" to ImgFmt("libwebp", "webp", "webp"), "bmp" to ImgFmt("bmp", "bmp", "image2"),
        "gif" to ImgFmt("gif", "gif", "gif"), "tiff" to ImgFmt("tiff", "tiff", "image2"), "ico" to ImgFmt("png", "ico", "ico"), "tga" to ImgFmt("targa", "tga", "image2"),
        "jp2" to ImgFmt("jpeg2000", "jp2", "image2"), "avif" to ImgFmt("libaom-av1", "avif", "avif"))

    fun imageFilters(o: ImageOpt, keyColor: String?): String {
        val f = mutableListOf<String>()
        when (o.rotate) { 90 -> f += "transpose=1"; 180 -> f += "hflip,vflip"; 270 -> f += "transpose=2" }
        if (o.flipH) f += "hflip"; if (o.flipV) f += "vflip"
        when {
            o.scalePercent in 1..999 && o.scalePercent != 100 -> f += "scale=trunc(iw*${o.scalePercent}/100):trunc(ih*${o.scalePercent}/100):flags=lanczos"
            o.width > 0 && o.height > 0 -> f += if (o.keepAspect) "scale=${o.width}:${o.height}:force_original_aspect_ratio=decrease:flags=lanczos" else "scale=${o.width}:${o.height}:flags=lanczos"
            o.width > 0 -> f += "scale=${o.width}:-1:flags=lanczos"
            o.height > 0 -> f += "scale=-1:${o.height}:flags=lanczos"
        }
        if (o.maxSide > 0) f += "scale='min(iw,${o.maxSide})':'min(ih,${o.maxSide})':force_original_aspect_ratio=decrease:flags=lanczos"
        if (o.format == "ico") f += "scale='min(256,iw)':'min(256,ih)':force_original_aspect_ratio=decrease"
        if (o.gray) f += "format=gray"
        if (keyColor != null && o.background != "keep") f += "format=rgba,colorkey=0x${keyColor.removePrefix("#")}:${Fmt.n(o.backgroundFuzz / 100.0 + 0.01)}:0.08"
        return f.joinToString(",")
    }

    fun imageArgs(o: ImageOpt, input: String, out: File, keyColor: String?): List<String> {
        val f = imageFormats[o.format] ?: throw ConvertException("Нельзя записать ${o.format.uppercase()}")
        val a = mutableListOf("-hide_banner", "-y", "-i", input)
        val vf = imageFilters(o, keyColor)
        // formats without transparency (and "replace background") are flattened onto a solid colour
        val flatten = o.format in setOf("jpg", "bmp", "jp2") || (o.background == "color")
        if (flatten) {
            val bg = (if (o.background == "color") o.backgroundColor else "#FFFFFF").replace("#", "0x")
            a += listOf("-filter_complex", "[0:v]${if (vf.isEmpty()) "" else "$vf,"}format=rgba,split[f1][f2];[f1]drawbox=x=0:y=0:w=iw:h=ih:color=$bg@1:t=fill[bg];[bg][f2]overlay=format=auto[o]", "-map", "[o]")
        } else if (vf.isNotEmpty()) a += listOf("-vf", vf)
        a += listOf("-frames:v", "1", "-c:v", f.codec)
        when (o.format) {
            "jpg" -> a += listOf("-q:v", "${(2 + (100 - o.quality) * 0.29).roundToInt().coerceIn(1, 31)}", "-pix_fmt", if (o.gray) "gray" else "yuvj444p")
            "webp" -> a += listOf("-quality", "${o.quality}", "-lossless", if (o.quality >= 100) "1" else "0")
            "avif" -> a += listOf("-crf", "${(50 - o.quality * 0.35).roundToInt().coerceIn(0, 63)}", "-cpu-used", "6", "-still-picture", "1", "-pix_fmt", "yuv420p")
            "jp2" -> a += listOf("-q:v", "${(2 + (100 - o.quality) * 0.29).roundToInt().coerceIn(1, 31)}")
            "png" -> a += listOf("-compression_level", "9")
            "bmp" -> a += listOf("-pix_fmt", "bgr24")
            "tga" -> a += listOf("-pix_fmt", "bgra")
            "ico" -> a += listOf("-pix_fmt", "rgba")
            "tiff" -> a += listOf("-compression_algo", "lzw")
        }
        if (o.strip) a += listOf("-map_metadata", "-1")
        if (f.muxer == "image2") a += listOf("-update", "1")
        a += listOf("-f", f.muxer, out.absolutePath)
        return a
    }

    /** images (already decoded to PNG files) → animated GIF */
    fun gifFromImages(o: ImageOpt, pngs: List<File>, w: Int, h: Int, out: File, work: File): List<String> {
        val list = File(work, "list.txt")
        list.writeText(pngs.joinToString("\n") { "file '${it.absolutePath.replace("'", "'\\''")}'\nduration ${Fmt.n(o.gifDelay / 1000.0)}" } + "\nfile '${pngs.last().absolutePath.replace("'", "'\\''")}'\n")
        return listOf("-hide_banner", "-y", "-f", "concat", "-safe", "0", "-i", list.absolutePath,
            "-filter_complex", "scale=$w:$h:force_original_aspect_ratio=decrease:flags=lanczos,pad=$w:$h:(ow-iw)/2:(oh-ih)/2:black,setsar=1,fps=${Fmt.n(1000.0 / max(20, o.gifDelay))},split[a][b];[a]palettegen[p];[b][p]paletteuse",
            "-loop", "0", "-f", "gif", out.absolutePath)
    }

    fun estimate(o: VideoOpt, mi: MediaInfo?): Long {
        if (mi == null || mi.duration <= 0) return 0
        var dur = mi.duration
        if (o.trimEnd > o.trimStart && o.trimEnd > 0) dur = o.trimEnd - o.trimStart else if (o.trimStart > 0) dur = max(0.0, dur - o.trimStart)
        val aK = if (o.audio == "remove" || !mi.hasAudio) 0 else o.audioBitrate
        if (o.mode == QualityMode.TargetSize) return (o.targetMb * 1048576).toLong()
        if (o.mode == QualityMode.Bitrate) return ((o.bitrateKbps + aK) * 125 * dur).toLong()
        if (o.codec == "copy") return mi.size
        var w = if (o.width > 0) o.width else mi.width; var h = if (o.height > 0) o.height else if (o.width > 0 && mi.width > 0) o.width * mi.height / mi.width else mi.height
        if (o.height > 0 && o.width == 0 && mi.height > 0) w = o.height * mi.width / mi.height
        val fps = if (o.fps > 0) o.fps else if (mi.fps > 0) mi.fps else 25.0
        val codec = if (o.codec == "auto") containers[o.format]?.defVideo ?: "h264" else o.codec
        if (o.format == "gif" || o.format == "apng") { w = if (o.width > 0) o.width else min(480, w); h = if (mi.width > 0) w * mi.height / mi.width else h; return (w * h * min(fps, 15.0) * dur * (if (o.format == "gif") 0.12 else 0.35)).toLong() }
        val bpp = when (codec) { "hevc" -> 0.045; "av1" -> 0.035; "vp9" -> 0.05; "vp8" -> 0.09; "mpeg2" -> 0.2; "mpeg4", "wmv", "theora" -> 0.13; "prores" -> 1.6; "dnxhd" -> 1.4; else -> 0.07 }
        val qf = Math.pow(2.0, (o.quality - 70) / 15.0)
        return ((w * h * fps * bpp * qf / 1000 + aK) * 125 * dur).toLong()
    }
    fun estimateAudio(o: AudioOpt, mi: MediaInfo?): Long {
        if (mi == null || mi.duration <= 0) return 0
        var dur = mi.duration
        if (o.trimEnd > o.trimStart && o.trimEnd > 0) dur = o.trimEnd - o.trimStart else if (o.trimStart > 0) dur = max(0.0, dur - o.trimStart)
        val sr = if (o.sampleRate > 0) o.sampleRate else if (mi.sampleRate > 0) mi.sampleRate else 44100
        val ch = if (o.channels > 0) o.channels else mi.channels.coerceIn(1, 8); val bits = if (o.bitDepth > 0) o.bitDepth else 16
        val pcm = sr * ch * bits / 8.0 * dur
        return when (o.format) { "wav", "aiff" -> pcm.toLong(); "flac", "alac", "caf", "wv", "tta" -> (pcm * 0.6).toLong(); "amr" -> (12200 / 8.0 * dur).toLong(); "dts" -> ((o.bitrate * 4).coerceIn(320, 1509) * 125 * dur).toLong(); else -> (o.bitrate * 125 * dur).toLong() }
    }
}
