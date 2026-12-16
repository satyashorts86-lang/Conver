package com.conver.app

import com.antonkarpenko.ffmpegkit.FFprobeKit

class MediaInfo {
    var duration = 0.0; var size = 0L; var hasVideo = false; var hasAudio = false; var width = 0; var height = 0; var fps = 0.0
    var vcodec: String? = null; var acodec: String? = null; var sampleRate = 0; var channels = 0; var audioBitrate = 0; var bits = 0
    val summary: String get() = listOfNotNull(
        if (hasVideo) "${width}×${height}" else null, if (hasVideo && fps > 0) "${Fmt.n(Math.round(fps * 100) / 100.0)} fps" else null, vcodec?.uppercase(),
        if (hasAudio) listOfNotNull(acodec?.uppercase(), if (sampleRate > 0) "${Fmt.n(sampleRate / 1000.0)} кГц" else null, when (channels) { 1 -> "моно"; 2 -> "стерео"; 0 -> null; else -> "$channels кан." }).joinToString(" ") else null,
        if (duration > 0) Fmt.time(duration) else null).joinToString(" · ")
}

object Probe {
    private val cache = HashMap<String, MediaInfo>()
    /** path may be a file path or a "saf:" parameter */
    fun media(path: String, key: String = path): MediaInfo? {
        synchronized(cache) { cache[key]?.let { return it } }
        val s = FFprobeKit.getMediaInformation(path)
        val info = s.mediaInformation ?: return null
        val mi = MediaInfo()
        mi.duration = info.duration?.toDoubleOrNull() ?: 0.0
        mi.size = info.size?.toLongOrNull() ?: 0L
        for (st in info.streams ?: emptyList()) {
            val p = st.allProperties
            when (st.type) {
                "video" -> if (!mi.hasVideo) {
                    val attached = p?.optJSONObject("disposition")?.optInt("attached_pic", 0) == 1
                    if (attached) continue
                    mi.hasVideo = true; mi.vcodec = st.codec; mi.width = st.width?.toInt() ?: 0; mi.height = st.height?.toInt() ?: 0
                    val fr = st.averageFrameRate ?: st.realFrameRate
                    if (fr != null && fr.contains('/')) { val a = fr.split('/'); val den = a[1].toDoubleOrNull() ?: 0.0; if (den > 0) mi.fps = (a[0].toDoubleOrNull() ?: 0.0) / den }
                }
                "audio" -> if (!mi.hasAudio) {
                    mi.hasAudio = true; mi.acodec = st.codec; mi.sampleRate = st.sampleRate?.toIntOrNull() ?: 0
                    mi.channels = p?.optInt("channels", 0) ?: 0; mi.audioBitrate = st.bitrate?.toIntOrNull() ?: 0
                    mi.bits = p?.optString("bits_per_raw_sample")?.toIntOrNull() ?: p?.optInt("bits_per_sample", 0) ?: 0
                }
            }
        }
        if (!mi.hasVideo && !mi.hasAudio) return null
        synchronized(cache) { cache[key] = mi }
        return mi
    }
}
