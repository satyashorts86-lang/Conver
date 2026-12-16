package com.conver.app

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.media.MediaPlayer
import android.net.Uri
import android.view.MotionEvent
import android.view.View
import android.widget.VideoView
import com.antonkarpenko.ffmpegkit.FFmpegKit
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.concurrent.ConcurrentHashMap
import kotlin.math.abs

/** Plays a video (in a VideoView) or an audio file (MediaPlayer) with one simple interface. */
class MediaCtl(ctx: Context, val uri: Uri, val video: VideoView?) {
    private var mp: MediaPlayer? = null
    @Volatile var ready = false
    var lastPos = 0
    var onReady: (() -> Unit)? = null
    init {
        if (video != null) {
            video.setOnPreparedListener { p -> ready = true; p.setVolume(1f, 1f); video.seekTo(maxOf(1, lastPos)); onReady?.invoke() }
            video.setOnErrorListener { _, _, _ -> true }
            video.setOnCompletionListener { lastPos = 0 }
            video.setVideoURI(uri)
        } else {
            mp = MediaPlayer().apply {
                try {
                    setDataSource(ctx, uri)
                    setOnPreparedListener { ready = true; onReady?.invoke() }
                    setOnErrorListener { _, _, _ -> true }
                    setOnCompletionListener { lastPos = 0 }
                    prepareAsync()
                } catch (e: Exception) { ErrorLog.log("Плеер: ${e.message}") }
            }
        }
    }
    val playing: Boolean get() = try { if (video != null) video.isPlaying else mp?.isPlaying == true } catch (_: Exception) { false }
    val pos: Int get() = try { if (!ready) lastPos else if (video != null) video.currentPosition else mp!!.currentPosition } catch (_: Exception) { lastPos }
    val dur: Int get() = try { if (!ready) 0 else if (video != null) video.duration else mp!!.duration } catch (_: Exception) { 0 }
    fun play() { if (!ready) return; if (video != null) video.start() else mp?.start() }
    fun pause() { try { if (video != null) video.pause() else mp?.pause() } catch (_: Exception) { } }
    fun seek(ms: Int) { lastPos = ms; if (!ready) return; try { if (video != null) video.seekTo(ms) else mp?.seekTo(ms) } catch (_: Exception) { } }
    fun release() { try { video?.stopPlayback(); mp?.release() } catch (_: Exception) { }; mp = null; ready = false }
}

/** Builds a small array of loudness peaks for drawing a waveform (FFmpeg → raw PCM → buckets). */
object Waveform {
    private val cache = ConcurrentHashMap<String, FloatArray>()
    fun cached(key: String) = cache[key]
    fun load(c: Context, f: InFile, dur: Double, n: Int = 140): FloatArray? {
        val key = f.uri.toString(); cache[key]?.let { return it }
        val raw = File(c.cacheDir, "wave_${key.hashCode()}.raw")
        try {
            val rate = if (dur <= 0 || dur < 300) 2000 else if (dur < 1800) 500 else 200
            FFmpegKit.executeWithArguments(arrayOf("-v", "error", "-y", "-i", Engine.param(c, f), "-vn", "-ac", "1", "-ar", "$rate", "-f", "s16le", raw.absolutePath))
            if (!raw.exists() || raw.length() < 4) return null
            val bb = ByteBuffer.wrap(raw.readBytes()).order(ByteOrder.LITTLE_ENDIAN).asShortBuffer()
            val total = bb.remaining(); val out = FloatArray(n); val per = maxOf(1, total / n)
            for (i in 0 until n) {
                var m = 0; val s = i * per; val e = minOf(total, s + per)
                for (k in s until e) { val v = abs(bb.get(k).toInt()); if (v > m) m = v }
                out[i] = m / 32768f
            }
            val mx = out.maxOrNull()?.takeIf { it > 0.01f } ?: 1f
            for (i in out.indices) out[i] = (out[i] / mx).coerceIn(0.04f, 1f)
            cache[key] = out; return out
        } catch (e: Exception) { ErrorLog.log("Волна: ${e.message}"); return null } finally { raw.delete() }
    }
}

/** Waveform with a trim range (two handles) and a playhead. Times are in seconds. */
class WaveView(c: Context) : View(c) {
    var peaks: FloatArray? = null; set(v) { field = v; invalidate() }
    var duration = 0.0; set(v) { field = v; invalidate() }
    var start = 0.0; var end = 0.0      // end == 0 → till the end
    var playhead = 0.0; set(v) { field = v; invalidate() }
    var onTrim: ((Double, Double) -> Unit)? = null
    var onSeek: ((Double) -> Unit)? = null
    private val d = resources.displayMetrics.density
    private val pOn = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#3B82F6") }
    private val pOff = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#3A3D52") }
    private val pSel = Paint().apply { color = Color.parseColor("#1A3B82F6") }
    private val pHandle = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#22D3EE"); strokeWidth = 2.5f * d }
    private val pHead = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.WHITE; strokeWidth = 2f * d }
    private val pText = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#9A9BB0"); textSize = 10f * d }
    private val top = 16f * d; private val pad = 10f * d
    private var drag = 0  // 1 start, 2 end, 3 seek
    private val endT get() = if (end > 0) end else duration

    private fun x(t: Double) = (pad + (width - 2 * pad) * (if (duration > 0) t / duration else 0.0)).toFloat()
    private fun t(x: Float) = ((x - pad) / (width - 2 * pad) * duration).coerceIn(0.0, duration)

    override fun onDraw(cv: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val mid = top + (h - top) / 2; val amp = (h - top) / 2 - 6 * d
        // time labels
        if (duration > 0) for (i in 0..3) { val tt = duration * i / 3; val s = Fmt.time(tt); val tx = x(tt) - (if (i == 3) pText.measureText(s) else if (i == 0) 0f else pText.measureText(s) / 2); cv.drawText(s, tx, 11f * d, pText) }
        val xs = x(start); val xe = x(endT)
        cv.drawRect(xs, top, xe, h, pSel)
        val p = peaks
        if (p == null) { cv.drawLine(pad, mid, w - pad, mid, pOff); }
        else {
            val bw = (w - 2 * pad) / p.size
            for (i in p.indices) {
                val cx = pad + bw * (i + 0.5f); val hh = maxOf(2f * d, p[i] * amp)
                cv.drawRoundRect(RectF(cx - bw * 0.3f, mid - hh, cx + bw * 0.3f, mid + hh), bw * 0.3f, bw * 0.3f, if (cx in xs..xe) pOn else pOff)
            }
        }
        // handles
        for (hx in floatArrayOf(xs, xe)) { cv.drawLine(hx, top, hx, h, pHandle); cv.drawCircle(hx, top + 5 * d, 5 * d, pHandle); cv.drawCircle(hx, h - 5 * d, 5 * d, pHandle) }
        if (playhead > 0) { val px = x(playhead); cv.drawLine(px, top, px, h, pHead) }
    }

    override fun onTouchEvent(e: MotionEvent): Boolean {
        if (duration <= 0) return false
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                parent?.requestDisallowInterceptTouchEvent(true)
                val ds = abs(e.x - x(start)); val de = abs(e.x - x(endT)); val near = 28 * d
                drag = if (ds < near && ds <= de) 1 else if (de < near) 2 else 3
                move(e.x); return true
            }
            MotionEvent.ACTION_MOVE -> { move(e.x); return true }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                if (drag == 1 || drag == 2) onTrim?.invoke(start, if (end >= duration - 0.05) 0.0 else end)
                drag = 0; parent?.requestDisallowInterceptTouchEvent(false); return true
            }
        }
        return super.onTouchEvent(e)
    }
    private fun move(px: Float) {
        val tt = t(px)
        when (drag) {
            1 -> start = minOf(tt, endT - 0.5).coerceAtLeast(0.0)
            2 -> end = maxOf(tt, start + 0.5).coerceAtMost(duration)
            3 -> { playhead = tt; onSeek?.invoke(tt) }
        }
        invalidate()
    }
}
