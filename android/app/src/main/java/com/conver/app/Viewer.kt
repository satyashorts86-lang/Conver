package com.conver.app

import android.app.Dialog
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.pdf.PdfRenderer
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.TextView
import android.widget.VideoView
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import java.util.concurrent.Executors

/** Full-screen preview of a converted file inside CONVER: video/audio player, picture, PDF pages, file info. */
class Viewer(private val a: AppCompatActivity, private val ui: Ui, private val share: () -> Unit, private val openExternal: () -> Unit) {
    private val h = Handler(Looper.getMainLooper())
    private val bg = Executors.newSingleThreadExecutor()
    private var media: MediaCtl? = null

    fun show(uri: Uri, name: String, original: Long = 0) {
        val ext = name.substringAfterLast('.', "").lowercase()
        val kind = when (ext) {
            in setOf("mp4", "mkv", "avi", "mov", "webm", "wmv", "flv", "mpeg", "mpg", "m4v", "3gp", "ts", "ogv", "mxf", "divx", "xvid", "asf") -> "video"
            in Formats.AudioIn -> "audio"
            "pdf" -> "pdf"
            in Formats.ImageIn -> "image"
            else -> "other"
        }
        val d = Dialog(a, android.R.style.Theme_Black_NoTitleBar_Fullscreen)
        val root = LinearLayout(a).apply { orientation = LinearLayout.VERTICAL; setBackgroundColor(ui.col(R.color.bg)) }
        // header
        val head = ui.hbox().apply { setPadding(ui.dp(6), ui.dp(30), ui.dp(12), ui.dp(8)) }
        head.addView(ImageView(a).apply { setImageResource(R.drawable.ic_close); setColorFilter(ui.col(R.color.text)); setPadding(ui.dp(12), ui.dp(12), ui.dp(12), ui.dp(12)); setOnClickListener { d.dismiss() } }, LinearLayout.LayoutParams(ui.dp(48), ui.dp(48)))
        val tcol = ui.vbox().apply { layoutParams = LinearLayout.LayoutParams(0, -2, 1f) }
        tcol.addView(ui.text("Результат", 18f, bold = true)); tcol.addView(ui.text(name, 12.5f, R.color.muted).apply { maxLines = 1; ellipsize = android.text.TextUtils.TruncateAt.MIDDLE })
        head.addView(tcol); root.addView(head)
        val sv = ScrollView(a); val box = ui.vbox(14); sv.addView(box); root.addView(sv, LinearLayout.LayoutParams(-1, 0, 1f))
        val info = ui.text("Читаю файл…", 13f, R.color.cyan)
        var seek: SeekBar? = null; var time: TextView? = null; var playIcon: ImageView? = null

        when (kind) {
            "video", "audio" -> {
                val fl = FrameLayout(a).apply { background = ContextCompat.getDrawable(a, R.drawable.bg_media) }
                val big = ImageView(a).apply { setImageResource(R.drawable.ic_play); background = ContextCompat.getDrawable(a, R.drawable.bg_play); setPadding(ui.dp(16), ui.dp(16), ui.dp(16), ui.dp(16)) }
                if (kind == "video") { val vv = VideoView(a); fl.addView(vv, FrameLayout.LayoutParams(-1, -1, Gravity.CENTER)); media = MediaCtl(a, uri, vv) }
                else { fl.addView(ImageView(a).apply { setImageResource(R.drawable.ic_music); setColorFilter(ui.col(R.color.accent)); alpha = .35f }, FrameLayout.LayoutParams(ui.dp(90), ui.dp(90), Gravity.CENTER)); media = MediaCtl(a, uri, null) }
                fl.addView(big, FrameLayout.LayoutParams(ui.dp(64), ui.dp(64), Gravity.CENTER))
                fl.setOnClickListener { val m = media ?: return@setOnClickListener; if (m.playing) m.pause() else m.play(); big.visibility = if (m.playing) View.GONE else View.VISIBLE }
                box.addView(fl, LinearLayout.LayoutParams(-1, if (kind == "video") ui.dp(240) else ui.dp(140)))
                val ctl = ui.hbox().apply { setPadding(0, ui.dp(6), 0, ui.dp(6)) }
                playIcon = ImageView(a).apply { setImageResource(R.drawable.ic_play); setColorFilter(ui.col(R.color.text)); setPadding(ui.dp(8), ui.dp(8), ui.dp(8), ui.dp(8)); setOnClickListener { fl.performClick() } }
                ctl.addView(playIcon, LinearLayout.LayoutParams(ui.dp(40), ui.dp(40)))
                seek = SeekBar(a).apply { progressTintList = android.content.res.ColorStateList.valueOf(ui.col(R.color.accent)); thumbTintList = progressTintList
                    setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener { override fun onProgressChanged(s: SeekBar, p: Int, u: Boolean) { if (u) media?.seek(p) }; override fun onStartTrackingTouch(s: SeekBar) {}; override fun onStopTrackingTouch(s: SeekBar) {} }) }
                ctl.addView(seek, LinearLayout.LayoutParams(0, -2, 1f))
                time = ui.text("0:00", 12f, R.color.muted); ctl.addView(time)
                box.addView(ctl)
                if (kind == "audio") {
                    val wv = WaveView(a).apply { background = ContextCompat.getDrawable(a, R.drawable.bg_wave); onSeek = { t -> media?.seek((t * 1000).toInt()) } }
                    box.addView(wv, LinearLayout.LayoutParams(-1, ui.dp(100)).apply { bottomMargin = ui.dp(10) })
                    bg.execute { val f = InFile.from(a, uri); val mi = Engine.probe(a, f); val p = mi?.let { Waveform.load(a, f, it.duration) }; h.post { if (mi != null) { wv.duration = mi.duration; wv.peaks = p } } }
                    h.post(object : Runnable { override fun run() { if (!d.isShowing) return; media?.let { wv.playhead = it.pos / 1000.0 }; h.postDelayed(this, 120) } })
                }
            }
            "image" -> {
                val iv = ImageView(a).apply { scaleType = ImageView.ScaleType.FIT_CENTER; background = ContextCompat.getDrawable(a, R.drawable.bg_media); adjustViewBounds = true }
                box.addView(iv, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = ui.dp(10) })
                bg.execute { val b = decode(uri); h.post { if (b != null) iv.setImageBitmap(b) else iv.setImageResource(R.drawable.ic_image) } }
            }
            "pdf" -> bg.execute {
                val pages = mutableListOf<Bitmap>(); var count = 0
                try { a.contentResolver.openFileDescriptor(uri, "r")?.use { pfd -> PdfRenderer(pfd).use { r -> count = r.pageCount
                    for (i in 0 until minOf(count, 20)) r.openPage(i).use { p -> val w = 1080; val bm = Bitmap.createBitmap(w, (w.toFloat() * p.height / p.width).toInt(), Bitmap.Config.ARGB_8888); bm.eraseColor(-1); p.render(bm, null, null, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY); pages += bm } } } } catch (e: Exception) { ErrorLog.log("Просмотр PDF", e) }
                h.post { for (bm in pages) box.addView(ImageView(a).apply { setImageBitmap(bm); adjustViewBounds = true }, box.childCount - 1, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = ui.dp(8) })
                    if (count > 20) box.addView(ui.note("Показаны первые 20 страниц из $count"), box.childCount - 1) }
            }
            else -> box.addView(ui.note("Этот формат нельзя показать внутри CONVER — откройте его в другом приложении."))
        }
        box.addView(ui.card(ui.section("О файле"), info))
        // file info
        bg.execute {
            val f = InFile.from(a, uri)
            val parts = mutableListOf("Формат: ${ext.uppercase()}", "Размер: ${Fmt.size(f.size)}" + if (original > 0 && f.size > 0) "  (${f.size * 100 / original}% от исходного)" else "")
            when (kind) {
                "video", "audio" -> Engine.probe(a, f)?.let { mi -> parts += "Длительность: ${Fmt.time(mi.duration)}"; if (mi.hasVideo) parts += "Видео: ${mi.width}×${mi.height}, ${Fmt.n(Math.round(mi.fps * 100) / 100.0)} fps, ${mi.vcodec?.uppercase()}"; if (mi.hasAudio) parts += "Звук: ${mi.acodec?.uppercase()}, ${mi.sampleRate / 1000.0} кГц, " + (if (mi.channels == 1) "моно" else if (mi.channels == 2) "стерео" else "${mi.channels} кан.") + (if (mi.audioBitrate > 0) ", ${mi.audioBitrate / 1000} кбит/с" else "") }
                "image" -> { val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }; try { a.contentResolver.openInputStream(uri)?.use { BitmapFactory.decodeStream(it, null, o) } } catch (_: Exception) { }; if (o.outWidth > 0) parts += "Размер картинки: ${o.outWidth}×${o.outHeight}" }
            }
            parts += "Где лежит: Загрузки/CONVER"
            h.post { info.text = parts.joinToString("\n") }
        }
        // actions
        root.addView(ui.vbox(12).apply { setBackgroundColor(ui.col(R.color.panel))
            addView(ui.buttons(ui.button("Поделиться") { share() }, ui.button("Открыть в…") { openExternal() })) })
        val tick = object : Runnable { override fun run() { if (!d.isShowing) return; val m = media
            if (m != null && m.ready) { seek?.max = m.dur; if (seek?.isPressed != true) seek?.progress = m.pos; time?.text = Fmt.time(m.pos / 1000.0) + " / " + Fmt.time(m.dur / 1000.0); playIcon?.setImageResource(if (m.playing) R.drawable.ic_pause else R.drawable.ic_play) }
            h.postDelayed(this, 200) } }
        d.setContentView(root)
        d.setOnDismissListener { media?.release(); media = null }
        d.show(); d.window?.setLayout(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT); d.window?.clearFlags(WindowManager.LayoutParams.FLAG_FULLSCREEN)
        h.post(tick)
    }

    private fun decode(uri: Uri): Bitmap? = try {
        val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }; a.contentResolver.openInputStream(uri)?.use { BitmapFactory.decodeStream(it, null, o) }
        var s = 1; while (o.outWidth / s > 2000 || o.outHeight / s > 2000) s *= 2
        a.contentResolver.openInputStream(uri)?.use { BitmapFactory.decodeStream(it, null, BitmapFactory.Options().apply { inSampleSize = s }) } ?: Engine.decodeBitmap(a, uri)
    } catch (_: Throwable) { try { Engine.decodeBitmap(a, uri) } catch (_: Throwable) { null } }
}
