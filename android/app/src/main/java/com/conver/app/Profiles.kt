package com.conver.app

data class Profile(val name: String, val hint: String, val cat: Category, val opt: Any)

object Profiles {
    val builtIn = listOf(
        Profile("YouTube 1080p", "H.264, AAC 192k", Category.Video, VideoOpt(format = "mp4", codec = "h264", height = 1080, quality = 78)),
        Profile("TikTok / Reels / Shorts", "1080×1920, 30 fps", Category.Video, VideoOpt(format = "mp4", codec = "h264", width = 1080, height = 1920, fps = 30.0, quality = 75, audioBitrate = 160)),
        Profile("Instagram пост 1:1", "1080×1080", Category.Video, VideoOpt(format = "mp4", codec = "h264", width = 1080, height = 1080, fps = 30.0, quality = 72)),
        Profile("Instagram 4:5", "1080×1350", Category.Video, VideoOpt(format = "mp4", codec = "h264", width = 1080, height = 1350, fps = 30.0, quality = 72)),
        Profile("Telegram", "720p, компактно", Category.Video, VideoOpt(format = "mp4", codec = "h264", height = 720, quality = 65, audioBitrate = 128)),
        Profile("WhatsApp (до 16 МБ)", "480p", Category.Video, VideoOpt(format = "mp4", codec = "h264", height = 480, mode = QualityMode.TargetSize, targetMb = 15.0, audioBitrate = 96)),
        Profile("Discord (до 10 МБ)", "720p", Category.Video, VideoOpt(format = "mp4", codec = "h264", height = 720, mode = QualityMode.TargetSize, targetMb = 9.5, audioBitrate = 96)),
        Profile("Сжать (H.265)", "в 2–3 раза меньше", Category.Video, VideoOpt(format = "mp4", codec = "hevc", quality = 70)),
        Profile("GIF для мессенджеров", "480px, 12 fps", Category.Video, VideoOpt(format = "gif", width = 480, fps = 12.0)),
        Profile("Веб WebM (VP9)", "для сайтов", Category.Video, VideoOpt(format = "webm", codec = "vp9", quality = 70)),
        Profile("MP3 320", "максимум", Category.Audio, AudioOpt(format = "mp3", bitrate = 320)),
        Profile("MP3 192", "стандарт", Category.Audio, AudioOpt(format = "mp3", bitrate = 192)),
        Profile("FLAC без потерь", "", Category.Audio, AudioOpt(format = "flac")),
        Profile("M4A для iPhone", "AAC 256", Category.Audio, AudioOpt(format = "m4a", bitrate = 256)),
        Profile("Подкаст", "MP3 моно, громкость", Category.Audio, AudioOpt(format = "mp3", bitrate = 96, channels = 1, normalize = true, sampleRate = 44100)),
        Profile("Голосовое (OPUS)", "32 кбит/с", Category.Audio, AudioOpt(format = "opus", bitrate = 32, channels = 1)),
        Profile("Для сайта (WEBP)", "1920px, 82%", Category.Image, ImageOpt(format = "webp", width = 1920, quality = 82, strip = true)),
        Profile("Сжать JPG", "85%", Category.Image, ImageOpt(format = "jpg", quality = 85, strip = true)),
        Profile("Instagram", "1080×1350", Category.Image, ImageOpt(format = "jpg", width = 1080, height = 1350, quality = 92)),
        Profile("Прозрачный фон (PNG)", "однотонный фон", Category.Image, ImageOpt(format = "png", background = "transparent")),
        Profile("Значок ICO", "", Category.Image, ImageOpt(format = "ico")),
        Profile("Печать 300 DPI", "JPG", Category.Image, ImageOpt(format = "jpg", quality = 95, dpi = 300)),
    )
    fun autoVideo(mi: MediaInfo, cur: VideoOpt) = cur.copy(codec = "auto", mode = QualityMode.Quality, width = 0, height = if (mi.height > 2160) 2160 else 0,
        fps = if (mi.fps > 60) 60.0 else 0.0, audio = "auto", quality = if (mi.height >= 2160) 72 else if (mi.height >= 1080) 75 else 78,
        audioBitrate = if (mi.audioBitrate > 0) (mi.audioBitrate / 1000).coerceIn(96, 256) else 192)
    fun autoAudio(mi: MediaInfo, cur: AudioOpt): AudioOpt {
        val lossless = mi.acodec in setOf("flac", "alac", "wavpack", "tta", "ape") || mi.acodec?.startsWith("pcm") == true
        return cur.copy(sampleRate = 0, channels = 0, bitDepth = 0, normalize = false, bitrate = if (lossless) 320 else if (mi.audioBitrate > 0) ((mi.audioBitrate / 1000.0 / 32).toInt() * 32).coerceIn(96, 320) else 192)
    }
}
