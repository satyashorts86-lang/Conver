package com.conver.app

import android.Manifest
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.BitmapFactory
import android.graphics.Rect
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.PopupMenu
import android.widget.ProgressBar
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import androidx.documentfile.provider.DocumentFile
import com.google.android.material.bottomnavigation.BottomNavigationView
import com.google.android.material.slider.Slider
import java.io.File
import java.util.Locale
import kotlin.math.roundToInt

class MainActivity : AppCompatActivity() {
    private lateinit var ui: Ui
    private lateinit var content: FrameLayout
    private lateinit var nav: BottomNavigationView
    private val h = Handler(Looper.getMainLooper())
    private var page = "video"
    private var handledFiles = false
    private val files = mapOf(Category.Video to mutableListOf<InFile>(), Category.Audio to mutableListOf(), Category.Image to mutableListOf(), Category.Document to mutableListOf())
    private val custom = HashMap<Uri, Any>()   // per-file own settings
    private val infos = HashMap<Uri, String>()
    private val media = HashMap<Uri, MediaInfo>()
    private var vOpt = Store.opt(Category.Video, VideoOpt::class.java, VideoOpt())
    private var aOpt = Store.opt(Category.Audio, AudioOpt::class.java, AudioOpt())
    private var iOpt = Store.opt(Category.Image, ImageOpt::class.java, ImageOpt())
    private var dOpt = Store.opt(Category.Document, DocOpt::class.java, DocOpt())
    private var extractFormat = "mp3"
    private var vTarget: String? = null              // video page: audio format to extract instead of a video format
    private val mode = HashMap<Category, String>()    // "merge" from the home tools
    private val cur = HashMap<Category, Int>()        // file shown in the editor
    private var showSettings = false
    private var media0: MediaCtl? = null; private var mediaView: View? = null
    private var waveView: WaveView? = null; private var seekBar: android.widget.SeekBar? = null; private var timeText: TextView? = null; private var playBtn: ImageView? = null
    private val bg = java.util.concurrent.Executors.newFixedThreadPool(2)

    private val pickFiles = registerForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { l -> if (!l.isNullOrEmpty()) addUris(l, cat()) }
    private val pickTree = registerForActivityResult(ActivityResultContracts.OpenDocumentTree()) { u -> if (u != null) addTree(u) }
    private val pickOut = registerForActivityResult(ActivityResultContracts.OpenDocumentTree()) { u ->
        if (u != null) { try { contentResolver.takePersistableUriPermission(u, Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION) } catch (_: Exception) { }; Store.setOutTree(u); show("settings") }
    }
    private val askPerm = registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        ui = Ui(this); content = findViewById(R.id.content); nav = findViewById(R.id.nav)
        // Android 15 draws apps under the status bar: keep the header below the clock/icons (bottom is handled by the nav bar)
        androidx.core.view.ViewCompat.setOnApplyWindowInsetsListener(findViewById(R.id.root)) { v, insets ->
            val b = insets.getInsets(androidx.core.view.WindowInsetsCompat.Type.systemBars() or androidx.core.view.WindowInsetsCompat.Type.displayCutout())
            v.setPadding(b.left, b.top, b.right, 0); insets
        }
        nav.setOnItemSelectedListener { show(when (it.itemId) { R.id.t_home -> "home"; R.id.t_audio -> "audio"; R.id.t_image -> "image"; R.id.t_queue -> "queue"; else -> "video" }); true }
        findViewById<View>(R.id.menu).setOnClickListener { v ->
            PopupMenu(this, v).apply {
                menu.add(0, 1, 0, "История"); menu.add(0, 2, 0, "Настройки"); menu.add(0, 3, 0, "Отчёт об ошибке"); menu.add(0, 4, 0, "О программе")
                setOnMenuItemClickListener { when (it.itemId) { 1 -> show("history"); 2 -> show("settings"); 3 -> report(); else -> about() }; true }
            }.show()
        }
        JobQueue.listeners += ql
        JobQueue.onFinished = { j ->
            if (JobQueue.active == 0) {
                val ok = JobQueue.jobs.none { it.status == JobStatus.Failed }
                val sb = com.google.android.material.snackbar.Snackbar.make(findViewById(R.id.content), if (ok) "✓ Готово. Файлы в «Загрузки/CONVER»" else "Готово, есть ошибки — см. «Очередь»", com.google.android.material.snackbar.Snackbar.LENGTH_LONG)
                val last = JobQueue.jobs.lastOrNull { it.status == JobStatus.Done && it.outputs.isNotEmpty() }
                if (last != null) sb.setAction("Посмотреть") { viewResult(last.outputs[0], last.outputNames[0], last.inSize) }.setActionTextColor(ui.col(R.color.cyan))
                sb.setAnchorView(nav).show()
            }
        }
        handleIntent(intent)
        if (page == "video" && !handledFiles) show("home")
        h.post(object : Runnable { override fun run() { if (page == "queue") refreshQueue(); h.postDelayed(this, 500) } })
        h.post(object : Runnable { override fun run() { tickMedia(); h.postDelayed(this, 120) } })
    }
    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); handleIntent(intent) }
    override fun onDestroy() { JobQueue.listeners -= ql; releaseMedia(); super.onDestroy() }
    override fun onPause() { media0?.pause(); super.onPause() }

    private fun handleIntent(i: Intent?) {
        i ?: return
        if (i.getStringExtra("tab") == "queue") { nav.selectedItemId = R.id.t_queue; return }
        val uris = mutableListOf<Uri>()
        when (i.action) {
            Intent.ACTION_SEND -> (if (Build.VERSION.SDK_INT >= 33) i.getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java) else @Suppress("DEPRECATION") i.getParcelableExtra(Intent.EXTRA_STREAM))?.let { uris += it }
            Intent.ACTION_SEND_MULTIPLE -> (if (Build.VERSION.SDK_INT >= 33) i.getParcelableArrayListExtra(Intent.EXTRA_STREAM, Uri::class.java) else @Suppress("DEPRECATION") i.getParcelableArrayListExtra(Intent.EXTRA_STREAM))?.let { uris += it }
            Intent.ACTION_VIEW -> i.data?.let { uris += it }
        }
        if (uris.isNotEmpty()) { handledFiles = true; addUris(uris, null) }
    }

    private fun cat(): Category = when (page) { "audio" -> Category.Audio; "image" -> Category.Image; "doc" -> Category.Document; else -> Category.Video }
    private fun toast(s: String) = Toast.makeText(this, s, Toast.LENGTH_LONG).show()

    // ---------------- files ----------------
    /** target == null → detect the section automatically */
    private fun addUris(uris: List<Uri>, target: Category?) {
        var skipped = 0; val added = HashMap<Category, Int>()
        for (u in uris) {
            try { contentResolver.takePersistableUriPermission(u, Intent.FLAG_GRANT_READ_URI_PERMISSION) } catch (_: Exception) { }
            val f = InFile.from(this, u)
            var c = Formats.detect(f.name, f.mime)
            if (target != null) c = when {
                c == target -> target
                target == Category.Audio && c == Category.Video -> Category.Audio
                target == Category.Video && f.ext == "gif" -> Category.Video
                target == Category.Document && c == Category.Image -> Category.Document
                else -> null
            }
            if (c == null) { skipped++; continue }
            val list = files[c]!!; if (list.none { it.uri == u }) { list += f; added[c] = (added[c] ?: 0) + 1; describe(f, c) }
        }
        if (skipped > 0) toast("Пропущено $skipped: формат не распознан или не подходит для этого раздела")
        val best = added.maxByOrNull { it.value }?.key
        if (target == null && best != null) { if (best == Category.Document) show("doc") else nav.selectedItemId = when (best) { Category.Audio -> R.id.t_audio; Category.Image -> R.id.t_image; else -> R.id.t_video } }
        else show(page)
    }
    private fun addTree(tree: Uri) {
        val c = cat(); toast("Ищу файлы в папке…")
        bg.execute {
            val out = mutableListOf<Uri>()
            fun walk(d: DocumentFile, depth: Int) { if (depth > 5) return; for (x in d.listFiles()) { if (x.isDirectory) walk(x, depth + 1) else if (Formats.detect(x.name ?: "", x.type) != null) out += x.uri } }
            DocumentFile.fromTreeUri(this, tree)?.let { walk(it, 0) }
            h.post { if (out.isEmpty()) toast("Подходящих файлов нет") else addUris(out, c) }
        }
    }
    private fun describe(f: InFile, c: Category) {
        infos[f.uri] = "определяю…"
        bg.execute {
            val info = try {
                when (c) {
                    Category.Video, Category.Audio -> Engine.probe(this, f)?.let { media[f.uri] = it; it.summary + " · " + Fmt.size(f.size) } ?: "не читается — файл повреждён?"
                    Category.Image -> {
                        val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
                        contentResolver.openInputStream(f.uri)?.use { BitmapFactory.decodeStream(it, null, o) }
                        (if (o.outWidth > 0) "${o.outWidth}×${o.outHeight} · " else "") + f.ext.uppercase() + " · " + Fmt.size(f.size)
                    }
                    Category.Document -> f.ext.uppercase() + " · " + Fmt.size(f.size)
                }
            } catch (e: Exception) { "ошибка: ${e.message}" }
            infos[f.uri] = info
            h.post { if (page != "queue" && page != "history" && page != "settings") show(page, keepScroll = true) }
        }
    }

    // ---------------- pages ----------------
    private var scroll: ScrollView? = null
    fun show(p: String, keepScroll: Boolean = false) {
        val y = if (keepScroll) scroll?.scrollY ?: 0 else 0
        val old = page
        if (p != old) releaseMedia()
        page = p
        content.removeAllViews()
        val title = findViewById<TextView>(R.id.title); val sub = findViewById<TextView>(R.id.subtitle)
        when (p) {
            "home" -> { title.text = "CONVER"; sub.text = "конвертер видео, аудио и фото"; content.addView(homePage()) }
            "queue" -> { title.text = "Очередь"; sub.text = "массовая конвертация"; content.addView(queuePage()) }
            "history" -> { title.text = "История"; sub.text = "все конвертации"; content.addView(historyPage()) }
            "settings" -> { title.text = "Настройки"; sub.text = "CONVER"; content.addView(settingsPage()) }
            else -> { val c = cat(); title.text = c.title; sub.text = when (c) { Category.Video -> "FFmpeg · 22 формата, 12 кодеков"; Category.Audio -> "FFmpeg · 16 форматов"; Category.Image -> "FFmpeg + Android · 11 форматов"; Category.Document -> "PDF ↔ изображения, TXT → PDF" }; content.addView(categoryPage(c)) }
        }
        if (keepScroll) scroll?.post { scroll?.scrollTo(0, y) }
        if (!keepScroll) { content.alpha = 0f; content.animate().alpha(1f).setDuration(180).start() }
    }

    // ---------------- home ----------------
    private fun homePage(): View {
        val sv = ScrollView(this); scroll = sv; val box = ui.vbox(14); sv.addView(box)
        // tools
        val tools = ui.card(ui.section("Инструменты"))
        val items = listOf(
            Triple("Видео", R.drawable.ic_video) { nav.selectedItemId = R.id.t_video },
            Triple("Аудио", R.drawable.ic_audio) { nav.selectedItemId = R.id.t_audio },
            Triple("Фото", R.drawable.ic_image) { nav.selectedItemId = R.id.t_image },
            Triple("PDF", R.drawable.ic_doc) { show("doc") },
            Triple("Сжать видео", R.drawable.ic_compress) { startCompress(Category.Video) },
            Triple("Сжать фото", R.drawable.ic_compress) { startCompress(Category.Image) },
            Triple("Сжать музыку", R.drawable.ic_compress) { startCompress(Category.Audio) },
            Triple("Склеить", R.drawable.ic_merge) { mode[Category.Audio] = "merge"; nav.selectedItemId = R.id.t_audio; toast("Добавьте 2 и больше аудио — они склеятся в один файл") },
            Triple("Громкость", R.drawable.ic_volume) { aOpt.normalize = true; Store.saveOpt(Category.Audio, aOpt); nav.selectedItemId = R.id.t_audio; toast("Выравнивание громкости включено") },
            Triple("Видео → GIF", R.drawable.ic_gif) { vOpt.format = "gif"; vTarget = null; Store.saveOpt(Category.Video, vOpt); nav.selectedItemId = R.id.t_video })
        for (row in items.chunked(4)) {
            val r = ui.hbox().apply { layoutParams = ui.lp(bottom = 8) }
            for ((label, icon, act) in row + List(4 - row.size) { Triple("", 0) {} }) {
                if (icon == 0) { r.addView(View(this), LinearLayout.LayoutParams(0, 1, 1f).apply { marginStart = ui.dp(2); marginEnd = ui.dp(2) }); continue }
                val cell = ui.vbox().apply { gravity = Gravity.CENTER_HORIZONTAL; setOnClickListener { act() }; background = ContextCompat.getDrawable(this@MainActivity, R.drawable.bg_row); setPadding(0, ui.dp(8), 0, ui.dp(8)) }
                cell.addView(ImageView(this).apply { setImageResource(icon); setColorFilter(ui.col(R.color.accent)); background = ContextCompat.getDrawable(this@MainActivity, R.drawable.bg_icon); setPadding(ui.dp(10), ui.dp(10), ui.dp(10), ui.dp(10)); layoutParams = LinearLayout.LayoutParams(ui.dp(46), ui.dp(46)) })
                cell.addView(ui.text(label, 11.5f, R.color.text).apply { gravity = Gravity.CENTER; maxLines = 2; setPadding(ui.dp(2), ui.dp(5), ui.dp(2), 0) })
                r.addView(cell, LinearLayout.LayoutParams(0, -2, 1f).apply { marginStart = ui.dp(2); marginEnd = ui.dp(2) })
            }
            tools.addView(r)
        }
        box.addView(tools)
        // two big tiles
        fun tile(t: String, icon: Int, act: () -> Unit) = ui.vbox(14).apply {
            background = ContextCompat.getDrawable(this@MainActivity, R.drawable.bg_tile); gravity = Gravity.CENTER; setOnClickListener { act() }
            addView(ImageView(this@MainActivity).apply { setImageResource(icon); setColorFilter(0xFFFFFFFF.toInt()); layoutParams = LinearLayout.LayoutParams(ui.dp(34), ui.dp(34)) })
            addView(ui.text(t, 15f, bold = true).apply { setTextColor(0xFFFFFFFF.toInt()); gravity = Gravity.CENTER; setPadding(0, ui.dp(6), 0, 0) })
        }
        box.addView(ui.hbox().apply {
            layoutParams = ui.lp(bottom = 12)
            addView(tile("Видео → Аудио", R.drawable.ic_swap) { vTarget = "mp3"; mode.remove(Category.Video); nav.selectedItemId = R.id.t_video }, LinearLayout.LayoutParams(0, ui.dp(110), 1f))
            addView(tile("Обрезка аудио", R.drawable.ic_cut) { mode.remove(Category.Audio); nav.selectedItemId = R.id.t_audio; toast("Добавьте аудио и потяните голубые края на волне") }, LinearLayout.LayoutParams(0, ui.dp(110), 1f).apply { marginStart = ui.dp(10) })
        })
        // exported files
        val done = Store.history().filter { it.status == "Done" && it.outputs.isNotEmpty() }
        box.addView(ui.hbox().apply {
            setPadding(ui.dp(2), 0, 0, ui.dp(6))
            addView(ui.section("Готовые файлы").apply { layoutParams = LinearLayout.LayoutParams(0, -2, 1f) })
            if (done.isNotEmpty()) addView(ui.text("Все →", 13f, R.color.accent).apply { setPadding(ui.dp(10), ui.dp(4), ui.dp(4), ui.dp(4)); setOnClickListener { show("history") } })
        })
        if (done.isEmpty()) box.addView(ui.note("Здесь появятся файлы, которые вы сконвертируете."))
        for (r in done.take(30)) for ((i, u) in r.outputs.withIndex().take(5)) {
            val name = r.names.getOrNull(i) ?: r.title; val ext = name.substringAfterLast('.', "")
            val row = ui.hbox().apply { background = ContextCompat.getDrawable(this@MainActivity, R.drawable.bg_row); setPadding(ui.dp(8), ui.dp(8), ui.dp(2), ui.dp(8)); layoutParams = ui.lp(bottom = 6) }
            row.addView(ImageView(this).apply { setImageResource(R.drawable.ic_play); background = ContextCompat.getDrawable(this@MainActivity, R.drawable.bg_play); setPadding(ui.dp(9), ui.dp(9), ui.dp(9), ui.dp(9)); layoutParams = LinearLayout.LayoutParams(ui.dp(40), ui.dp(40)); setOnClickListener { viewResult(Uri.parse(u), name, r.sizeIn) } })
            val col = ui.vbox().apply { setPadding(ui.dp(10), 0, 0, 0); layoutParams = LinearLayout.LayoutParams(0, -2, 1f) }
            col.addView(ui.text(name, 14f).apply { maxLines = 1; ellipsize = android.text.TextUtils.TruncateAt.MIDDLE })
            col.addView(ui.text(r.info.substringBefore(" · ") + " · " + Fmt.size(r.sizeOut), 12f, R.color.muted))
            row.addView(col)
            row.addView(ImageView(this).apply { setImageResource(R.drawable.ic_more); setColorFilter(ui.col(R.color.muted)); setPadding(ui.dp(10), ui.dp(10), ui.dp(10), ui.dp(10)); setOnClickListener { v ->
                PopupMenu(this@MainActivity, v).apply { menu.add("Посмотреть"); menu.add("Открыть"); menu.add("Поделиться"); menu.add("Убрать из списка")
                    setOnMenuItemClickListener { when (it.title) { "Посмотреть" -> viewResult(Uri.parse(u), name, r.sizeIn); "Открыть" -> open(Uri.parse(u), Saver.mime(ext)); "Поделиться" -> share(listOf(Uri.parse(u)), listOf(name)); else -> { Store.deleteHistory(r.id); show("home") } }; true } }.show() } })
            row.setOnClickListener { viewResult(Uri.parse(u), name, r.sizeIn) }
            box.addView(row)
        }
        return sv
    }
    // ---------------- compression (home buttons "Сжать …") ----------------
    private val compLevel = HashMap<Category, Int>()   // 0 слабо, 1 средне, 2 сильно
    private val compNames = listOf("Слабо", "Средне", "Сильно")
    private fun startCompress(c: Category) {
        mode[c] = "compress"; if (c == Category.Video) vTarget = null
        applyCompress(c, compLevel[c] ?: 1)
        nav.selectedItemId = when (c) { Category.Video -> R.id.t_video; Category.Audio -> R.id.t_audio; else -> R.id.t_image }
        show(page, true)
    }
    private fun applyCompress(c: Category, lv: Int) {
        compLevel[c] = lv
        when (c) {
            Category.Video -> { vOpt = VideoOpt(format = "mp4", codec = if (lv == 0) "h264" else "hevc", quality = listOf(68, 60, 48)[lv], speed = "medium",
                height = listOf(0, 0, 720)[lv], audio = "aac", audioBitrate = listOf(160, 128, 96)[lv], trimStart = vOpt.trimStart, trimEnd = vOpt.trimEnd); Store.saveOpt(c, vOpt) }
            Category.Audio -> { aOpt = AudioOpt(format = if (aOpt.format in setOf("mp3", "m4a", "aac", "ogg", "opus")) aOpt.format else "mp3", bitrate = listOf(192, 128, 96)[lv], copyIfPossible = false, trimStart = aOpt.trimStart, trimEnd = aOpt.trimEnd); Store.saveOpt(c, aOpt) }
            Category.Image -> { iOpt = ImageOpt(format = if (iOpt.format in setOf("jpg", "webp", "avif", "heic")) iOpt.format else "jpg", quality = listOf(85, 72, 60)[lv], maxSide = listOf(0, 2560, 1600)[lv], strip = true); Store.saveOpt(c, iOpt) }
            else -> {}
        }
    }
    /** song already smaller than the chosen level: never raise its bitrate */
    private fun audioFor(f: InFile): AudioOpt { val mi = media[f.uri]; val src = (mi?.audioBitrate ?: 0) / 1000
        return if (src in 1 until aOpt.bitrate + 8) aOpt.copy(bitrate = maxOf(32, (src * 0.8).toInt() / 8 * 8)) else aOpt.copy() }
    private fun compressCard(c: Category): View {
        val lv = compLevel[c] ?: 1
        val card = ui.card(ui.hbox().apply {
            addView(ImageView(this@MainActivity).apply { setImageResource(R.drawable.ic_compress); setColorFilter(ui.col(R.color.accent)); layoutParams = LinearLayout.LayoutParams(ui.dp(22), ui.dp(22)) })
            addView(ui.section("  Сжатие").apply { setPadding(0, 0, 0, 0); layoutParams = LinearLayout.LayoutParams(0, -2, 1f) })
            addView(ImageView(this@MainActivity).apply { setImageResource(R.drawable.ic_close); setColorFilter(ui.col(R.color.muted)); setPadding(ui.dp(6), ui.dp(6), ui.dp(6), ui.dp(6)); setOnClickListener { mode.remove(c); show(page, true) } })
        })
        card.addView(View(this), LinearLayout.LayoutParams(1, ui.dp(8)))
        card.addView(ui.buttons(*compNames.mapIndexed { i, n -> ui.button(n, accent = i == lv) { applyCompress(c, i); show(page, true) } }.toTypedArray()))
        card.addView(ui.note(when (c) {
            Category.Video -> listOf("H.264, почти без потери качества", "H.265 — файл в 2–3 раза меньше, качество почти то же", "H.265 + 720p — очень маленький файл")[lv]
            Category.Audio -> listOf("192 кбит/с — на слух как оригинал", "128 кбит/с — хорошо для музыки", "96 кбит/с — самый маленький файл")[lv] + " · ${aOpt.format.uppercase()}"
            else -> listOf("Качество 85%, размер картинки прежний", "Качество 72%, не больше 2560 пикс.", "Качество 60%, не больше 1600 пикс.")[lv] + " · ${iOpt.format.uppercase()}, без EXIF и геотегов"
        }))
        val est = ui.text("", 15f, R.color.cyan, true).apply { setPadding(0, ui.dp(8), 0, 0) }
        card.addView(est)
        val l = files[c]!!; val inSize = l.sumOf { it.size }
        if (l.isEmpty()) est.text = "Добавьте файл — покажу, каким он станет"
        else if (c == Category.Image) {
            val f = curFile(c)!!; est.text = "Считаю размер…"; val o = iOpt.copy()
            bg.execute {
                val r = try { val dir = File(cacheDir, "est").apply { deleteRecursively(); mkdirs() }; val inp = Engine.imageInput(this, f, dir)
                    val out = File(dir, "e." + (Ff.imageFormats[o.format]?.ext ?: "jpg"))
                    if (o.format == "heic") null else { Engine.ff(Job(JobKind.Convert, c, listOf(f), o), Ff.imageArgs(o, inp, out, null), 0.0); out.length() } } catch (e: Exception) { null }
                h.post { if (r != null && r > 0) est.text = "${Fmt.size(f.size)} → примерно ${Fmt.size(r)}  (−${maxOf(0, 100 - r * 100 / maxOf(1, f.size))}%)" + (if (l.size > 1) " для «${f.name.take(18)}»" else "") else est.text = "Размер будет виден после сжатия" }
            }
        } else {
            var e = 0L; for (f in l) media[f.uri]?.let { e += if (c == Category.Video) Ff.estimate(vOpt, it) else Ff.estimateAudio(audioFor(f), it) }
            est.text = if (e > 0) "${Fmt.size(inSize)} → примерно ${Fmt.size(e)}  (−${maxOf(0, 100 - e * 100 / maxOf(1, inSize))}%)" else "Считаю размер…"
        }
        return card
    }
    private fun setOptQuiet(c: Category, o: Any) { val x = Store.fromJson(Store.toJson(o), opt(c).javaClass); when (c) { Category.Video -> vOpt = x as VideoOpt; Category.Audio -> aOpt = x as AudioOpt; Category.Image -> iOpt = x as ImageOpt; Category.Document -> dOpt = x as DocOpt }; Store.saveOpt(c, x) }

    // ---------------- editor ----------------
    private fun releaseMedia() { media0?.release(); media0 = null; mediaView = null; waveView = null; seekBar = null; timeText = null; playBtn = null }
    private fun curFile(c: Category): InFile? { val l = files[c]!!; if (l.isEmpty()) return null; val i = (cur[c] ?: 0).coerceIn(0, l.size - 1); cur[c] = i; return l[i] }
    private fun trimOf(c: Category) = if (c == Category.Video) vOpt.trimStart to vOpt.trimEnd else aOpt.trimStart to aOpt.trimEnd
    private fun setTrim(c: Category, s: Double, e: Double) { if (c == Category.Video) { vOpt.trimStart = s; vOpt.trimEnd = e } else { aOpt.trimStart = s; aOpt.trimEnd = e }; Store.saveOpt(c, opt(c)) }

    private fun tickMedia() {
        val m = media0 ?: return; val c = cat(); val dur = m.dur
        if (m.ready && dur > 0) {
            val pos = m.pos; m.lastPos = pos
            val (ts, te) = trimOf(c)
            if (m.playing && te > 0 && pos >= te * 1000) { m.pause(); m.seek((ts * 1000).toInt()) }
            seekBar?.apply { max = dur; if (!isPressed) progress = pos }
            timeText?.text = Fmt.time(pos / 1000.0) + " / " + Fmt.time(dur / 1000.0)
            waveView?.playhead = pos / 1000.0
        }
        playBtn?.setImageResource(if (m.playing) R.drawable.ic_pause else R.drawable.ic_play)
    }

    private fun mediaCard(c: Category, f: InFile): View {
        val card = ui.vbox(0).apply { background = ContextCompat.getDrawable(this@MainActivity, R.drawable.bg_card); layoutParams = ui.lp(bottom = 10); clipToOutline = true }
        val playable = c == Category.Video || c == Category.Audio
        if (playable) {
            // reuse the running player when the page is only being refreshed
            val reuse = media0?.takeIf { it.uri == f.uri } != null && mediaView != null
            val stage: View = if (reuse) mediaView!!.also { (it.parent as? ViewGroup)?.removeView(it) } else {
                releaseMedia()
                val fl = FrameLayout(this).apply { background = ContextCompat.getDrawable(this@MainActivity, R.drawable.bg_media) }
                if (c == Category.Video) {
                    val vv = android.widget.VideoView(this); fl.addView(vv, FrameLayout.LayoutParams(-1, -1, Gravity.CENTER))
                    media0 = MediaCtl(this, f.uri, vv)
                } else {
                    fl.addView(ImageView(this).apply { setImageResource(R.drawable.ic_music); setColorFilter(ui.col(R.color.accent)); alpha = .35f }, FrameLayout.LayoutParams(ui.dp(90), ui.dp(90), Gravity.CENTER))
                    media0 = MediaCtl(this, f.uri, null)
                }
                val big = ImageView(this).apply { setImageResource(R.drawable.ic_play); background = ContextCompat.getDrawable(this@MainActivity, R.drawable.bg_play); setPadding(ui.dp(16), ui.dp(16), ui.dp(16), ui.dp(16)); tag = "big" }
                fl.addView(big, FrameLayout.LayoutParams(ui.dp(62), ui.dp(62), Gravity.CENTER))
                fl.setOnClickListener { val m = media0 ?: return@setOnClickListener; if (m.playing) m.pause() else { val (ts, te) = trimOf(c); if (m.pos < ts * 1000 || (te > 0 && m.pos >= te * 1000 - 200)) m.seek((ts * 1000).toInt()); m.play() }; big.visibility = if (m.playing) View.GONE else View.VISIBLE }
                mediaView = fl; fl
            }
            val mi = media[f.uri]
            val hgt = if (c == Category.Video) { val w = resources.displayMetrics.widthPixels - ui.dp(28); if (mi != null && mi.width > 0) (w.toDouble() * mi.height / mi.width).toInt().coerceIn(ui.dp(150), ui.dp(320)) else ui.dp(200) } else ui.dp(130)
            card.addView(stage, LinearLayout.LayoutParams(-1, hgt))
            // controls
            val ctl = ui.hbox().apply { setPadding(ui.dp(8), ui.dp(4), ui.dp(12), 0) }
            playBtn = ImageView(this).apply { setImageResource(R.drawable.ic_play); setColorFilter(ui.col(R.color.text)); setPadding(ui.dp(8), ui.dp(8), ui.dp(8), ui.dp(8)); setOnClickListener { stage.performClick() } }
            ctl.addView(playBtn, LinearLayout.LayoutParams(ui.dp(40), ui.dp(40)))
            seekBar = android.widget.SeekBar(this).apply {
                progressTintList = android.content.res.ColorStateList.valueOf(ui.col(R.color.accent)); thumbTintList = progressTintList
                setOnSeekBarChangeListener(object : android.widget.SeekBar.OnSeekBarChangeListener {
                    override fun onProgressChanged(s: android.widget.SeekBar, p: Int, user: Boolean) { if (user) media0?.seek(p) }
                    override fun onStartTrackingTouch(s: android.widget.SeekBar) {}; override fun onStopTrackingTouch(s: android.widget.SeekBar) {} })
            }
            ctl.addView(seekBar, LinearLayout.LayoutParams(0, -2, 1f))
            timeText = ui.text("0:00 / " + Fmt.time(mi?.duration ?: 0.0), 12f, R.color.muted); ctl.addView(timeText)
            card.addView(ctl)
        } else if (c == Category.Image) {
            val iv = ImageView(this).apply { scaleType = ImageView.ScaleType.FIT_CENTER; background = ContextCompat.getDrawable(this@MainActivity, R.drawable.bg_media) }
            card.addView(iv, LinearLayout.LayoutParams(-1, ui.dp(220)))
            bg.execute { val b = try { val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }; contentResolver.openInputStream(f.uri)?.use { BitmapFactory.decodeStream(it, null, o) }
                var ss = 1; while (o.outWidth / ss > 1400 || o.outHeight / ss > 1400) ss *= 2
                contentResolver.openInputStream(f.uri)?.use { BitmapFactory.decodeStream(it, null, BitmapFactory.Options().apply { inSampleSize = ss }) } ?: Engine.decodeBitmap(this, f.uri) } catch (_: Throwable) { null }
                h.post { if (b != null) iv.setImageBitmap(b) } }
        } else {
            card.addView(ui.hbox().apply { setPadding(ui.dp(14), ui.dp(16), ui.dp(14), ui.dp(4)); addView(ImageView(this@MainActivity).apply { setImageResource(R.drawable.ic_doc); setColorFilter(ui.col(R.color.accent)); layoutParams = LinearLayout.LayoutParams(ui.dp(44), ui.dp(44)) }) })
        }
        // title
        val info = ui.vbox().apply { setPadding(ui.dp(14), ui.dp(8), ui.dp(14), ui.dp(12)) }
        info.addView(ui.text(f.base, 18f, bold = true).apply { maxLines = 2 })
        info.addView(ui.text((infos[f.uri] ?: "") + (if (custom.containsKey(f.uri)) "  ★ свои настройки" else ""), 12.5f, R.color.muted))
        card.addView(info)
        return card
    }

    private fun waveCard(c: Category, f: InFile): View? {
        val mi = media[f.uri] ?: return null; if (mi.duration <= 0 || !mi.hasAudio && c == Category.Audio) return null
        val card = ui.card()
        val (ts, te) = trimOf(c)
        val lbl = ui.text("", 12.5f, R.color.cyan)
        fun label(s: Double, e: Double) { val ee = if (e > 0) e else mi.duration; lbl.text = "Начало ${Fmt.time(s)}  ·  Конец ${Fmt.time(ee)}  ·  Длина ${Fmt.time(ee - s)}" }
        val wv = WaveView(this).apply { duration = mi.duration; start = ts.coerceAtMost(mi.duration); end = te.coerceAtMost(mi.duration); background = ContextCompat.getDrawable(this@MainActivity, R.drawable.bg_wave)
            peaks = Waveform.cached(f.uri.toString())
            onTrim = { s, e -> setTrim(c, s, e); label(s, e); bottomInfo?.text = estimate(c) }
            onSeek = { t -> media0?.seek((t * 1000).toInt()) } }
        waveView = wv
        if (wv.peaks == null) { if (!mi.hasAudio) wv.peaks = FloatArray(140) { 0.08f } else bg.execute { val p = Waveform.load(this, f, mi.duration); h.post { if (waveView === wv) wv.peaks = p } } }
        card.addView(ui.hbox().apply { addView(ImageView(this@MainActivity).apply { setImageResource(R.drawable.ic_cut); setColorFilter(ui.col(R.color.accent)); layoutParams = LinearLayout.LayoutParams(ui.dp(20), ui.dp(20)) }); addView(ui.section("  Обрезка").apply { setPadding(0, 0, 0, 0); layoutParams = LinearLayout.LayoutParams(0, -2, 1f) })
            if (ts > 0 || te > 0) addView(ui.text("Сбросить", 13f, R.color.accent).apply { setPadding(ui.dp(8), ui.dp(4), 0, ui.dp(4)); setOnClickListener { setTrim(c, 0.0, 0.0); show(page, true) } }) })
        card.addView(wv, LinearLayout.LayoutParams(-1, ui.dp(110)).apply { topMargin = ui.dp(8) })
        label(ts, te); card.addView(lbl.apply { setPadding(0, ui.dp(8), 0, 0) })
        card.addView(ui.note("Тяните голубые края, чтобы оставить нужный кусок. Нажмите на волну — перемотка." + if (files[c]!!.size > 1) " Обрезка применится ко всем файлам." else ""))
        return card
    }

    private fun chips(items: List<Pair<String, String>>, selected: String?, pick: (String) -> Unit): View {
        val hs = android.widget.HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false }
        val row = ui.hbox(); hs.addView(row)
        for ((key, label) in items) {
            val on = key == selected
            row.addView(ui.text(label, 14f, bold = true).apply {
                setTextColor(if (on) 0xFFFFFFFF.toInt() else ui.col(R.color.text)); gravity = Gravity.CENTER; minWidth = ui.dp(64)
                background = ContextCompat.getDrawable(this@MainActivity, if (on) R.drawable.chip_on else R.drawable.chip_off)
                setPadding(ui.dp(14), ui.dp(11), ui.dp(14), ui.dp(11)); setOnClickListener { pick(key) }
            }, LinearLayout.LayoutParams(-2, -2).apply { marginEnd = ui.dp(8) })
        }
        return hs
    }

    private fun formatCard(c: Category): View {
        val card = ui.card(ui.section("Формат"))
        when (c) {
            Category.Video -> {
                val vids = listOf("mp4", "mkv", "avi", "mov", "webm", "gif"); val auds = listOf("mp3", "wav", "flac", "aac", "m4a", "wma")
                val items = mutableListOf("mp3" to "MP3"); items += vids.map { it to it.uppercase() }; items += auds.drop(1).map { it to it.uppercase() }; items += "more" to "Ещё…"
                card.addView(chips(items, vTarget ?: vOpt.format) { k ->
                    when {
                        k == "more" -> { val outs = Formats.outputs(Category.Video); ui.choose("Все форматы видео", outs.map { it.label }, outs.indexOfFirst { it.ext == vOpt.format }) { vOpt.format = outs[it].ext; vTarget = null; changed() } }
                        k in auds -> { vTarget = k; show(page, true) }
                        else -> { vTarget = null; vOpt.format = k; if (vOpt.codec !in (Ff.containers[k]?.video ?: emptyList()) && vOpt.codec != "copy") vOpt.codec = "auto"; changed() }
                    } })
                card.addView(ui.note(if (vTarget != null) "Из видео будет извлечён только звук в ${vTarget!!.uppercase()}." else "Видео будет сохранено в ${vOpt.format.uppercase()}. MP3, WAV, FLAC, AAC, M4A, WMA — только звук."))
            }
            Category.Audio -> {
                val q = listOf("mp3", "m4a", "wav", "flac", "aac", "ogg", "opus", "wma")
                card.addView(chips(q.map { it to it.uppercase() } + ("more" to "Ещё…"), aOpt.format) { k ->
                    if (k == "more") { val outs = Formats.outputs(Category.Audio); ui.choose("Все форматы аудио", outs.map { it.label }, outs.indexOfFirst { it.ext == aOpt.format }) { aOpt.format = outs[it].ext; changed() } } else { aOpt.format = k; changed() } })
            }
            Category.Image -> {
                val q = listOf("jpg", "png", "webp", "heic", "avif", "gif", "ico")
                card.addView(chips(q.map { it to it.uppercase() } + ("more" to "Ещё…"), iOpt.format) { k ->
                    if (k == "more") { val outs = Formats.outputs(Category.Image).filter { it.ext != "pdf" }; ui.choose("Все форматы фото", outs.map { it.label }, outs.indexOfFirst { it.ext == iOpt.format }) { iOpt.format = outs[it].ext; changed() } } else { iOpt.format = k; changed() } })
            }
            Category.Document -> card.addView(chips(listOf("pdf" to "PDF", "jpg" to "JPG", "png" to "PNG"), dOpt.format) { k -> dOpt.format = k; changed() })
        }
        return card
    }

    private var bottomInfo: TextView? = null
    private fun target(c: Category) = when (c) { Category.Video -> vTarget ?: vOpt.format; Category.Audio -> aOpt.format; Category.Image -> iOpt.format; Category.Document -> dOpt.format }.uppercase()

    private fun categoryPage(c: Category): View {
        val root = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        val sv = ScrollView(this); scroll = sv
        val box = ui.vbox(14)
        sv.addView(box); root.addView(sv, LinearLayout.LayoutParams(-1, 0, 1f))
        val list = files[c]!!
        if (mode[c] == "merge") box.addView(ui.card(ui.hbox().apply {
            addView(ImageView(this@MainActivity).apply { setImageResource(R.drawable.ic_merge); setColorFilter(ui.col(R.color.accent)); layoutParams = LinearLayout.LayoutParams(ui.dp(22), ui.dp(22)) })
            addView(ui.text("  Режим объединения: файлы склеятся по порядку", 13.5f).apply { layoutParams = LinearLayout.LayoutParams(0, -2, 1f) })
            addView(ImageView(this@MainActivity).apply { setImageResource(R.drawable.ic_close); setColorFilter(ui.col(R.color.muted)); setPadding(ui.dp(6), ui.dp(6), ui.dp(6), ui.dp(6)); setOnClickListener { mode.remove(c); show(page, true) } })
        }))
        val f = curFile(c)
        if (f == null) {
            box.addView(ui.vbox(22).apply {
                background = ContextCompat.getDrawable(this@MainActivity, R.drawable.bg_drop); gravity = Gravity.CENTER; layoutParams = ui.lp(bottom = 10)
                addView(ImageView(this@MainActivity).apply { setImageResource(R.drawable.ic_upload); setColorFilter(ui.col(R.color.accent)); layoutParams = LinearLayout.LayoutParams(ui.dp(40), ui.dp(40)) })
                addView(ui.text(when (c) { Category.Video -> "Выберите видео"; Category.Audio -> "Выберите аудио"; Category.Image -> "Выберите фото"; Category.Document -> "Выберите PDF, фото или TXT" }, 17f, bold = true).apply { gravity = Gravity.CENTER; setPadding(0, ui.dp(8), 0, 0) })
                addView(ui.note("или нажмите «Поделиться → CONVER» в Галерее или Файлах").apply { gravity = Gravity.CENTER })
                setOnClickListener { pickFiles.launch(mimes(c)) }
            })
            box.addView(ui.buttons(ui.button("+ Файлы") { pickFiles.launch(mimes(c)) }, ui.button("+ Папка") { pickTree.launch(null) }))
        } else {
            box.addView(mediaCard(c, f))
            // file strip
            val strip = android.widget.HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; layoutParams = ui.lp(bottom = 10) }
            val sr = ui.hbox(); strip.addView(sr)
            list.forEachIndexed { i, x ->
                val on = x.uri == f.uri
                sr.addView(ui.hbox().apply {
                    background = ContextCompat.getDrawable(this@MainActivity, if (on) R.drawable.chip_on else R.drawable.chip_off); setPadding(ui.dp(12), ui.dp(7), ui.dp(4), ui.dp(7))
                    addView(ui.text(x.name, 12.5f).apply { maxLines = 1; maxWidth = ui.dp(150); ellipsize = android.text.TextUtils.TruncateAt.MIDDLE; if (on) setTextColor(0xFFFFFFFF.toInt()) })
                    addView(ImageView(this@MainActivity).apply { setImageResource(R.drawable.ic_close); setColorFilter(if (on) 0xFFFFFFFF.toInt() else ui.col(R.color.muted)); setPadding(ui.dp(6), 0, ui.dp(4), 0); setOnClickListener { list.remove(x); custom.remove(x.uri); if (on) releaseMedia(); show(page, true) } })
                    setOnClickListener { if (!on) { cur[c] = i; releaseMedia(); show(page, true) } else fileMenu(x, c) }
                }, LinearLayout.LayoutParams(-2, -2).apply { marginEnd = ui.dp(6) })
            }
            sr.addView(ui.text("+ Добавить", 13f, R.color.accent, true).apply { background = ContextCompat.getDrawable(this@MainActivity, R.drawable.chip_off); setPadding(ui.dp(14), ui.dp(8), ui.dp(14), ui.dp(8)); setOnClickListener { pickFiles.launch(mimes(c)) } })
            box.addView(strip)
            if (c == Category.Video || c == Category.Audio) waveCard(c, f)?.let { box.addView(it) }
        }
        if (mode[c] == "compress") box.addView(compressCard(c))
        box.addView(formatCard(c))
        // settings (collapsed by default — the format buttons cover the usual case)
        box.addView(ui.row("⚙  Качество, размер и другие настройки", if (showSettings) "скрыть" else "показать") { showSettings = !showSettings; show(page, true) })
        if (showSettings) {
            if (c != Category.Document) box.addView(profileCard(c))
            when (c) {
                Category.Video -> if (vTarget != null) { val brs = listOf(96, 128, 192, 256, 320); box.addView(ui.card(ui.section("Звук ${vTarget!!.uppercase()}"), ui.row("Битрейт", "${maxOf(192, vOpt.audioBitrate)} кбит/с") { ui.choose("Битрейт", brs.map { "$it кбит/с" }, brs.indexOf(vOpt.audioBitrate)) { vOpt.audioBitrate = brs[it]; changed() } }, ui.switch("Выровнять громкость", vOpt.normalize) { vOpt.normalize = it; Store.saveOpt(Category.Video, vOpt) })) } else videoSettings(box)
                Category.Audio -> audioSettings(box); Category.Image -> imageSettings(box); Category.Document -> docSettings(box)
            }
        }

        // bottom bar
        val bar = ui.vbox(12).apply { setBackgroundColor(ui.col(R.color.panel)) }
        bottomInfo = ui.text(estimate(c), 12.5f, R.color.cyan); bar.addView(bottomInfo)
        val label = when { mode[c] == "compress" -> if (list.size > 1) "Сжать ${list.size} файла" else "Сжать"; mode[c] == "merge" -> "Объединить (${list.size}) в ${target(c)}"; list.size > 1 -> "Конвертировать ${list.size} в ${target(c)}"; else -> "Конвертировать в ${target(c)}" }
        bar.addView(ui.hbox().apply {
            setPadding(0, ui.dp(8), 0, 0)
            addView(ui.button("Ещё…") { more(c) }, LinearLayout.LayoutParams(ui.dp(84), ui.dp(56)))
            addView(View(this@MainActivity), LinearLayout.LayoutParams(ui.dp(8), 1))
            addView(ui.button(label, accent = true) { convert(c) }.apply { textSize = 16f; isEnabled = list.isNotEmpty(); alpha = if (list.isEmpty()) 0.5f else 1f }, LinearLayout.LayoutParams(0, ui.dp(56), 1f))
        })
        root.addView(bar)
        return root
    }

    private fun mimes(c: Category) = when (c) {
        Category.Video -> arrayOf("video/*", "image/gif", "application/octet-stream", "application/x-matroska")
        Category.Audio -> arrayOf("audio/*", "video/*", "application/octet-stream")
        Category.Image -> arrayOf("image/*", "application/octet-stream")
        Category.Document -> arrayOf("application/pdf", "text/plain", "image/*")
    }

    private fun opt(c: Category): Any = when (c) { Category.Video -> vOpt; Category.Audio -> aOpt; Category.Image -> iOpt; Category.Document -> dOpt }
    private fun cloneOpt(c: Category): Any = Store.fromJson(Store.toJson(opt(c)), opt(c).javaClass)
    private fun setOpt(c: Category, o: Any) { when (c) { Category.Video -> vOpt = o as VideoOpt; Category.Audio -> aOpt = o as AudioOpt; Category.Image -> iOpt = o as ImageOpt; Category.Document -> dOpt = o as DocOpt }; Store.saveOpt(c, o); show(page, true) }
    private fun changed() { Store.saveOpt(cat(), opt(cat())); show(page, true) }

    private fun fileMenu(f: InFile, c: Category) {
        val items = mutableListOf("Задать текущие настройки только этому файлу", "Сбросить свои настройки", "Открыть")
        if (c == Category.Video || c == Category.Image) items += "Предпросмотр и сравнение"
        ui.dialog().setTitle(f.name).setItems(items.toTypedArray()) { _, i ->
            when (i) {
                0 -> { custom[f.uri] = cloneOpt(c); show(page, true); toast("Свои настройки сохранены для файла") }
                1 -> { custom.remove(f.uri); show(page, true) }
                2 -> open(f.uri, f.mime)
                3 -> preview(f, c)
            }
        }.show()
    }

    private fun profileCard(c: Category): View {
        val card = ui.card(ui.section("Профиль"))
        val builtin = Profiles.builtIn.filter { it.cat == c }; val user = Store.profiles(c)
        if (builtin.isNotEmpty() || user.isNotEmpty())
            card.addView(ui.row("Готовые настройки", "выбрать") {
                val names = builtin.map { it.name + if (it.hint.isNotEmpty()) " · ${it.hint}" else "" } + user.keys.map { "👤 $it" }
                ui.dialog().setTitle("Профиль").setItems(names.toTypedArray()) { _, i ->
                    val o = if (i < builtin.size) builtin[i].opt else Store.fromJson(user.values.toList()[i - builtin.size], opt(c).javaClass)
                    setOpt(c, Store.fromJson(Store.toJson(o), opt(c).javaClass)); toast("Профиль применён")
                }.show()
            })
        val auto = if (c == Category.Video || c == Category.Audio) ui.button("✨ Авто") {
            val mi = files[c]!!.firstNotNullOfOrNull { media[it.uri] } ?: run { toast("Сначала добавьте файл"); return@button }
            setOpt(c, if (c == Category.Video) Profiles.autoVideo(mi, vOpt) else Profiles.autoAudio(mi, aOpt)); toast("Подобрано по исходнику: ${mi.summary}")
        } else null
        val save = ui.button("Сохранить") { ui.input("Название профиля", "Мой профиль", numeric = false) { n -> if (n.isNotBlank()) { val m = Store.profiles(c); m[n.trim()] = Store.toJson(opt(c)); Store.saveProfiles(c, m); toast("Сохранено"); show(page, true) } } }
        val del = if (user.isNotEmpty()) ui.button("Удалить") { ui.choose("Удалить профиль", user.keys.toList(), -1) { i -> val m = Store.profiles(c); m.remove(m.keys.toList()[i]); Store.saveProfiles(c, m); show(page, true) } } else null
        card.addView(ui.buttons(auto, save, del))
        return card
    }

    // ---------- video ----------
    private val resList = listOf("Как в исходнике" to (0 to 0), "8K 7680×4320" to (7680 to 4320), "4K 3840×2160" to (3840 to 2160), "2K 2560×1440" to (2560 to 1440), "Full HD 1920×1080" to (1920 to 1080),
        "HD 1280×720" to (1280 to 720), "SD 854×480" to (854 to 480), "360p 640×360" to (640 to 360), "Вертикально 1080×1920" to (1080 to 1920), "Квадрат 1080×1080" to (1080 to 1080),
        "По высоте 1080" to (0 to 1080), "По высоте 720" to (0 to 720), "Свой размер…" to (-1 to -1))
    private fun videoSettings(box: LinearLayout) {
        val o = vOpt
        val outs = Formats.outputs(Category.Video)
        val anim = o.format == "gif" || o.format == "apng"
        val fmtCard = ui.card(ui.section("Формат и кодек"))
        fmtCard.addView(ui.row("Сохранить как", outs.first { it.ext == o.format }.name) { ui.choose("Формат", outs.map { it.label }, outs.indexOfFirst { it.ext == o.format }) { o.format = outs[it].ext; if (o.codec !in (Ff.containers[o.format]?.video ?: emptyList()) && o.codec != "copy") o.codec = "auto"; changed() } })
        if (!anim) {
            val allowed = Ff.containers[o.format]!!.video
            val codecs = Ff.videoCodecs.filter { it.first == "auto" || it.first == "copy" || it.first in allowed }
            fmtCard.addView(ui.row("Видеокодек", codecs.firstOrNull { it.first == o.codec }?.second ?: "Авто") { ui.choose("Кодек", codecs.map { it.second }, codecs.indexOfFirst { it.first == o.codec }) { o.codec = codecs[it].first; changed() } })
            val hasHw = Ff.encoders.any { it.endsWith("_mediacodec") }
            fmtCard.addView(ui.row("Кодирование", if (o.hardware == "gpu") "Аппаратное (чип телефона)" else "Процессор (лучше качество)") {
                ui.choose("Кодирование", listOf("Процессор — лучше качество", "Аппаратное — быстрее" + if (hasHw) "" else " (недоступно в этой сборке)"), if (o.hardware == "gpu") 1 else 0) { o.hardware = if (it == 1 && hasHw) "gpu" else "cpu"; if (it == 1 && !hasHw) toast("Аппаратный кодер недоступен — будет процессор"); changed() }
            })
        }
        box.addView(fmtCard)
        if (!anim) {
            val q = ui.card(ui.section("Качество и сжатие"))
            q.addView(ui.row("Режим", when (o.mode) { QualityMode.Quality -> "По качеству"; QualityMode.Bitrate -> "Битрейт"; QualityMode.TargetSize -> "Размер файла" }) { ui.choose("Режим", listOf("По качеству", "Битрейт (кбит/с)", "Размер файла (МБ)"), o.mode.ordinal) { o.mode = QualityMode.entries[it]; changed() } })
            when (o.mode) {
                QualityMode.Quality -> q.addView(ui.row("Качество", "${o.quality} — " + qName(o.quality)) { ui.slider("Качество", 0f, 100f, o.quality.toFloat(), 1f, { "${it.toInt()} — " + qName(it.toInt()) }) { o.quality = it.toInt(); changed() } })
                QualityMode.Bitrate -> q.addView(ui.row("Битрейт видео", "${o.bitrateKbps} кбит/с") { ui.input("Битрейт, кбит/с", "${o.bitrateKbps}") { o.bitrateKbps = it.toIntOrNull()?.coerceAtLeast(50) ?: o.bitrateKbps; changed() } })
                QualityMode.TargetSize -> q.addView(ui.row("Размер файла", "${Fmt.n(o.targetMb)} МБ") { ui.input("Размер, МБ", Fmt.n(o.targetMb)) { o.targetMb = it.replace(',', '.').toDoubleOrNull()?.coerceAtLeast(0.1) ?: o.targetMb; changed() } })
            }
            val speeds = listOf("fastest" to "Максимально быстро", "fast" to "Быстро", "medium" to "Сбалансировано", "slow" to "Медленно — меньше файл", "slowest" to "Очень медленно")
            q.addView(ui.row("Скорость", speeds.first { it.first == o.speed }.second) { ui.choose("Скорость кодирования", speeds.map { it.second }, speeds.indexOfFirst { it.first == o.speed }) { o.speed = speeds[it].first; changed() } })
            box.addView(q)
        }
        val fr = ui.card(ui.section("Размер кадра"))
        val ri = resList.indexOfFirst { it.second.first == o.width && it.second.second == o.height }.let { if (it < 0) resList.size - 1 else it }
        fr.addView(ui.row("Разрешение", if (ri == resList.size - 1) "${o.width}×${o.height}" else resList[ri].first) { ui.choose("Разрешение", resList.map { it.first }, ri) { i ->
            if (resList[i].second.first >= 0) { o.width = resList[i].second.first; o.height = resList[i].second.second; changed() }
            else ui.input("Ширина × высота (например 1600x900)", "${o.width}x${o.height}", numeric = false) { s -> val p = s.lowercase().split('x', '×', '*', ' ').mapNotNull { it.trim().toIntOrNull() }; if (p.size == 2) { o.width = p[0] / 2 * 2; o.height = p[1] / 2 * 2 }; changed() }
        } })
        val fpsL = listOf(0.0, 12.0, 15.0, 24.0, 25.0, 29.97, 30.0, 50.0, 60.0)
        fr.addView(ui.row("Частота кадров", if (o.fps == 0.0) "как в исходнике" else "${Fmt.n(o.fps)} fps") { ui.choose("FPS", fpsL.map { if (it == 0.0) "Как в исходнике" else "${Fmt.n(it)} fps" }, fpsL.indexOf(o.fps)) { o.fps = fpsL[it]; changed() } })
        val asp = listOf("keep" to "Как в исходнике", "16:9" to "16:9", "4:3" to "4:3", "1:1" to "1:1 квадрат", "9:16" to "9:16 вертикально", "4:5" to "4:5", "21:9" to "21:9")
        fr.addView(ui.row("Соотношение сторон", asp.firstOrNull { it.first == o.aspect }?.second ?: o.aspect) { ui.choose("Соотношение", asp.map { it.second }, asp.indexOfFirst { it.first == o.aspect }) { o.aspect = asp[it].first; changed() } })
        if (o.aspect != "keep") fr.addView(ui.row("Как подогнать", listOf("Чёрные поля", "Обрезать края", "Растянуть")[o.aspectFit]) { ui.choose("Подгонка", listOf("Чёрные поля", "Обрезать края", "Растянуть"), o.aspectFit) { o.aspectFit = it; changed() } })
        val rots = listOf(0, 90, 180, 270)
        fr.addView(ui.row("Поворот", listOf("нет", "90° по часовой", "180°", "90° против часовой")[rots.indexOf(o.rotate)]) { ui.choose("Поворот", listOf("Без поворота", "90° по часовой", "180°", "90° против часовой"), rots.indexOf(o.rotate)) { o.rotate = rots[it]; changed() } })
        fr.addView(ui.switch("Отразить по горизонтали", o.flipH) { o.flipH = it; Store.saveOpt(Category.Video, o) })
        fr.addView(ui.switch("Отразить по вертикали", o.flipV) { o.flipV = it; Store.saveOpt(Category.Video, o) })
        box.addView(fr)
        val tr = ui.card(ui.section("Обрезка и части"))
        tr.addView(ui.row("Начало", if (o.trimStart > 0) Fmt.time(o.trimStart) else "с начала") { ui.input("Начало (ч:мм:сс)", if (o.trimStart > 0) Fmt.time(o.trimStart) else "", numeric = false, hint = "0:15") { o.trimStart = Fmt.parseTime(it); changed() } })
        tr.addView(ui.row("Конец", if (o.trimEnd > 0) Fmt.time(o.trimEnd) else "до конца") { ui.input("Конец (ч:мм:сс)", if (o.trimEnd > 0) Fmt.time(o.trimEnd) else "", numeric = false, hint = "1:30") { o.trimEnd = Fmt.parseTime(it); changed() } })
        tr.addView(ui.row("Разделить на части", if (o.splitMinutes > 0) "по ${Fmt.n(o.splitMinutes)} мин" else "не делить") { ui.input("Длина части, минут (0 — не делить)", Fmt.n(o.splitMinutes)) { o.splitMinutes = it.replace(',', '.').toDoubleOrNull()?.coerceAtLeast(0.0) ?: 0.0; changed() } })
        box.addView(tr)
        if (!anim) {
            val au = ui.card(ui.section("Звук"))
            val audios = listOf("auto" to "Авто", "copy" to "Без перекодирования", "remove" to "Удалить звук", "aac" to "AAC", "mp3" to "MP3", "opus" to "Opus", "ac3" to "AC3", "flac" to "FLAC")
            au.addView(ui.row("Звуковая дорожка", audios.firstOrNull { it.first == o.audio }?.second ?: o.audio) { ui.choose("Звук", audios.map { it.second }, audios.indexOfFirst { it.first == o.audio }) { o.audio = audios[it].first; changed() } })
            val brs = listOf(64, 96, 128, 160, 192, 256, 320)
            if (o.audio != "remove") au.addView(ui.row("Битрейт звука", "${o.audioBitrate} кбит/с") { ui.choose("Битрейт звука", brs.map { "$it кбит/с" }, brs.indexOf(o.audioBitrate)) { o.audioBitrate = brs[it]; changed() } })
            au.addView(ui.switch("Нормализовать громкость", o.normalize) { o.normalize = it; Store.saveOpt(Category.Video, o) })
            val ex = listOf("mp3", "m4a", "aac", "flac", "wav", "ogg", "opus")
            au.addView(ui.row("Формат «Извлечь звук»", extractFormat.uppercase()) { ui.choose("Формат звука", ex.map { it.uppercase() }, ex.indexOf(extractFormat)) { extractFormat = ex[it]; show(page, true) } })
            box.addView(au)
        }
        val wm = ui.card(ui.section("Водяной знак"))
        wm.addView(ui.row("Текст", o.watermarkText.ifBlank { "нет" }) { ui.input("Текст водяного знака", o.watermarkText, numeric = false) { o.watermarkText = it; changed() } })
        if (o.watermarkText.isNotBlank()) {
            val pos = listOf("br" to "Справа внизу", "bl" to "Слева внизу", "tr" to "Справа вверху", "tl" to "Слева вверху", "c" to "По центру")
            wm.addView(ui.row("Положение", pos.first { it.first == o.watermarkPos }.second) { ui.choose("Положение", pos.map { it.second }, pos.indexOfFirst { it.first == o.watermarkPos }) { o.watermarkPos = pos[it].first; changed() } })
            wm.addView(ui.row("Прозрачность", "${o.watermarkOpacity}%") { ui.slider("Непрозрачность", 10f, 100f, o.watermarkOpacity.toFloat(), 5f, { "${it.toInt()}%" }) { o.watermarkOpacity = it.toInt(); changed() } })
            wm.addView(ui.row("Размер", "${o.watermarkSize}") { ui.slider("Размер текста", 1f, 20f, o.watermarkSize.toFloat(), 1f, { "${it.toInt()}" }) { o.watermarkSize = it.toInt(); changed() } })
        }
        box.addView(wm)
        box.addView(threadsCard(o.threads) { o.threads = it; changed() })
    }
    private fun qName(q: Int) = if (q >= 85) "почти без потерь" else if (q >= 70) "высокое" else if (q >= 50) "хорошее" else if (q >= 30) "среднее" else "маленький файл"
    private fun threadsCard(v: Int, set: (Int) -> Unit): View {
        val n = Runtime.getRuntime().availableProcessors(); val l = listOf(0) + (1..n).toList()
        return ui.card(ui.section("Производительность"), ui.row("Потоков процессора", if (v == 0) "авто ($n)" else "$v") { ui.choose("Потоки", l.map { if (it == 0) "Авто ($n)" else "$it" }, l.indexOf(v)) { set(l[it]) } })
    }

    // ---------- audio ----------
    private fun audioSettings(box: LinearLayout) {
        val o = aOpt
        val outs = Formats.outputs(Category.Audio)
        val af = Ff.audioFormats[o.format]
        box.addView(ui.card(ui.section("Формат"),
            ui.row("Сохранить как", outs.firstOrNull { it.ext == o.format }?.name ?: o.format) { ui.choose("Формат", outs.map { it.label }, outs.indexOfFirst { it.ext == o.format }) { o.format = outs[it].ext; changed() } },
            ui.note(Formats.all.filter { it.cat == Category.Audio && !it.write }.joinToString("\n") { "${it.name}: ${it.note}" })))
        val q = ui.card(ui.section("Качество"))
        val brs = listOf(32, 48, 64, 96, 128, 160, 192, 224, 256, 320)
        if (af != null && !af.lossless && o.format != "amr") q.addView(ui.row("Битрейт", "${o.bitrate} кбит/с") { ui.choose("Битрейт", brs.map { "$it кбит/с" }, brs.indexOf(o.bitrate)) { o.bitrate = brs[it]; changed() } })
        if (af?.lossless == true) q.addView(ui.note("Формат без потерь — качество сохраняется 1:1."))
        if (af?.lossless == true && o.format in setOf("wav", "aiff", "flac", "alac", "wv")) { val b = listOf(0, 16, 24); q.addView(ui.row("Разрядность", if (o.bitDepth == 0) "авто" else "${o.bitDepth} бит") { ui.choose("Разрядность", listOf("Авто", "16 бит", "24 бит"), b.indexOf(o.bitDepth)) { o.bitDepth = b[it]; changed() } }) }
        if (o.format != "amr") {
            val srs = listOf(0, 8000, 16000, 22050, 32000, 44100, 48000, 96000)
            q.addView(ui.row("Частота", if (o.sampleRate == 0) "как в исходнике" else "${Fmt.n(o.sampleRate / 1000.0)} кГц") { ui.choose("Частота", srs.map { if (it == 0) "Как в исходнике" else "${Fmt.n(it / 1000.0)} кГц" }, srs.indexOf(o.sampleRate)) { o.sampleRate = srs[it]; changed() } })
            q.addView(ui.row("Каналы", listOf("как в исходнике", "моно", "стерео")[o.channels]) { ui.choose("Каналы", listOf("Как в исходнике", "Моно", "Стерео"), o.channels) { o.channels = it; changed() } })
        } else q.addView(ui.note("AMR: всегда 8 кГц моно 12.2 кбит/с (голос)."))
        q.addView(ui.switch("Нормализовать громкость", o.normalize) { o.normalize = it; Store.saveOpt(Category.Audio, o) })
        q.addView(ui.switch("Без перекодирования, если формат совпадает", o.copyIfPossible) { o.copyIfPossible = it; Store.saveOpt(Category.Audio, o) })
        box.addView(q)
        box.addView(ui.card(ui.section("Обрезка"),
            ui.row("Начало", if (o.trimStart > 0) Fmt.time(o.trimStart) else "с начала") { ui.input("Начало (ч:мм:сс)", "", numeric = false, hint = "0:15") { o.trimStart = Fmt.parseTime(it); changed() } },
            ui.row("Конец", if (o.trimEnd > 0) Fmt.time(o.trimEnd) else "до конца") { ui.input("Конец (ч:мм:сс)", "", numeric = false, hint = "1:30") { o.trimEnd = Fmt.parseTime(it); changed() } }))
        box.addView(threadsCard(o.threads) { o.threads = it; changed() })
    }

    // ---------- images ----------
    private fun imageSettings(box: LinearLayout) {
        val o = iOpt
        val outs = Formats.outputs(Category.Image).filter { it.ext != "pdf" }
        val lossy = o.format in setOf("jpg", "webp", "avif", "jp2", "heic")
        val f = ui.card(ui.section("Формат и качество"),
            ui.row("Сохранить как", outs.firstOrNull { it.ext == o.format }?.name ?: o.format) { ui.choose("Формат", outs.map { it.label }, outs.indexOfFirst { it.ext == o.format }) { o.format = outs[it].ext; changed() } })
        if (lossy) f.addView(ui.row("Качество", "${o.quality}%") { ui.slider("Качество", 1f, 100f, o.quality.toFloat(), 1f, { "${it.toInt()}%" }) { o.quality = it.toInt(); changed() } })
        f.addView(ui.switch("Удалить метаданные (EXIF, геотеги)", o.strip) { o.strip = it; Store.saveOpt(Category.Image, o) })
        f.addView(ui.note(Formats.all.filter { it.cat == Category.Image && !it.write }.joinToString(", ") { it.name } + " — только чтение. Документы: раздел «Документы»."))
        box.addView(f)
        val sz = ui.card(ui.section("Размер"))
        sz.addView(ui.row("Размер", when { o.scalePercent > 0 -> "${o.scalePercent}%"; o.width > 0 || o.height > 0 -> "${if (o.width > 0) o.width else "авто"}×${if (o.height > 0) o.height else "авто"}"; else -> "без изменения" }) {
            ui.choose("Размер", listOf("Без изменения", "В процентах", "В пикселях"), if (o.scalePercent > 0) 1 else if (o.width > 0 || o.height > 0) 2 else 0) { i ->
                when (i) {
                    0 -> { o.scalePercent = 0; o.width = 0; o.height = 0; changed() }
                    1 -> ui.slider("Масштаб", 5f, 400f, if (o.scalePercent > 0) o.scalePercent.toFloat() else 50f, 5f, { "${it.toInt()}%" }) { o.scalePercent = it.toInt(); o.width = 0; o.height = 0; changed() }
                    else -> ui.input("Ширина × высота (пусто = авто), например 1920x или x1080", "${if (o.width > 0) o.width else ""}x${if (o.height > 0) o.height else ""}", numeric = false) { s -> val p = s.lowercase().split('x', '×'); o.width = p.getOrNull(0)?.trim()?.toIntOrNull() ?: 0; o.height = p.getOrNull(1)?.trim()?.toIntOrNull() ?: 0; o.scalePercent = 0; changed() }
                }
            }
        })
        if (o.width > 0 && o.height > 0) sz.addView(ui.switch("Сохранять пропорции", o.keepAspect) { o.keepAspect = it; Store.saveOpt(Category.Image, o) })
        val rots = listOf(0, 90, 180, 270)
        sz.addView(ui.row("Поворот", listOf("нет", "90° по часовой", "180°", "90° против часовой")[rots.indexOf(o.rotate)]) { ui.choose("Поворот", listOf("Без поворота", "90° по часовой", "180°", "90° против часовой"), rots.indexOf(o.rotate)) { o.rotate = rots[it]; changed() } })
        sz.addView(ui.switch("Отразить по горизонтали", o.flipH) { o.flipH = it; Store.saveOpt(Category.Image, o) })
        sz.addView(ui.switch("Отразить по вертикали", o.flipV) { o.flipV = it; Store.saveOpt(Category.Image, o) })
        box.addView(sz)
        val cl = ui.card(ui.section("Цвет, DPI и фон"))
        cl.addView(ui.switch("Оттенки серого", o.gray) { o.gray = it; Store.saveOpt(Category.Image, o) })
        cl.addView(ui.row("DPI (для JPG и PNG)", if (o.dpi > 0) "${o.dpi}" else "как в исходнике") { ui.input("DPI (0 — не менять)", "${o.dpi}") { o.dpi = it.toIntOrNull()?.coerceIn(0, 2400) ?: 0; changed() } })
        val bgs = listOf("keep" to "Оставить", "transparent" to "Удалить однотонный (прозрачный)", "color" to "Заменить цветом")
        cl.addView(ui.row("Фон", bgs.first { it.first == o.background }.second) { ui.choose("Фон", bgs.map { it.second }, bgs.indexOfFirst { it.first == o.background }) { o.background = bgs[it].first; changed() } })
        if (o.background == "color") cl.addView(ui.row("Цвет фона", o.backgroundColor) { ui.input("Цвет (#RRGGBB)", o.backgroundColor, numeric = false) { o.backgroundColor = if (it.startsWith("#")) it else "#$it"; changed() } })
        if (o.background != "keep") { cl.addView(ui.row("Чувствительность", "${o.backgroundFuzz}%") { ui.slider("Чувствительность", 1f, 50f, o.backgroundFuzz.toFloat(), 1f, { "${it.toInt()}%" }) { o.backgroundFuzz = it.toInt(); changed() } }); cl.addView(ui.note("Цвет фона берётся из левого верхнего угла. Для прозрачности сохраняйте в PNG, WEBP, TIFF или AVIF.")) }
        box.addView(cl)
        box.addView(ui.card(ui.section("GIF из изображений"), ui.row("Задержка кадра", "${o.gifDelay} мс") { ui.slider("Задержка кадра", 50f, 3000f, o.gifDelay.toFloat(), 50f, { "${it.toInt()} мс" }) { o.gifDelay = it.toInt(); changed() } }))
    }

    // ---------- documents ----------
    private fun docSettings(box: LinearLayout) {
        val o = dOpt
        val outs = listOf("pdf" to "PDF", "jpg" to "JPG (страницы)", "png" to "PNG (страницы)")
        val c = ui.card(ui.section("Формат"), ui.row("Сохранить как", outs.first { it.first == o.format }.second) { ui.choose("Формат", outs.map { it.second }, outs.indexOfFirst { it.first == o.format }) { o.format = outs[it].first; changed() } })
        if (o.format != "pdf" || files[Category.Document]!!.any { it.ext in Formats.ImageIn }) c.addView(ui.row("Разрешение", "${o.dpi} DPI") { ui.slider("Разрешение", 72f, 600f, o.dpi.toFloat(), 1f, { "${it.toInt()} DPI" }) { o.dpi = it.toInt(); changed() } })
        box.addView(c)
        box.addView(ui.card(ui.section("Что умеет телефон"),
            ui.note("✓ PDF → JPG / PNG (каждая страница отдельно)\n✓ Изображения → один PDF (кнопка «Ещё…» → «Собрать PDF» или формат PDF)\n✓ TXT → PDF\n\nWord, Excel, PowerPoint и электронные книги (EPUB, MOBI, FB2) на Android конвертировать нечем — для них есть CONVER для Windows (LibreOffice, Calibre, Pandoc).")))
    }

    private fun estimate(c: Category): String {
        val l = files[c]!!; if (l.isEmpty()) return "Добавьте файлы — здесь появится примерный размер результата"
        val inSize = l.sumOf { it.size }; var est = 0L; var known = true
        for (f in l) when (c) {
            Category.Video -> media[f.uri]?.let { est += Ff.estimate((custom[f.uri] as? VideoOpt) ?: vOpt, it) } ?: run { known = false }
            Category.Audio -> media[f.uri]?.let { est += Ff.estimateAudio((custom[f.uri] as? AudioOpt) ?: if (mode[c] == "compress") audioFor(f) else aOpt, it) } ?: run { known = false }
            else -> known = false
        }
        return "Файлов: ${l.size} · ${Fmt.size(inSize)}" + if (known && est > 0) "  →  примерно ${Fmt.size(est)} (${est * 100 / maxOf(1, inSize)}%)" else ""
    }

    // ---------------- actions ----------------
    private fun needPermissions() {
        val need = mutableListOf<String>()
        if (Build.VERSION.SDK_INT >= 33 && ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) need += Manifest.permission.POST_NOTIFICATIONS
        if (Build.VERSION.SDK_INT <= 28 && ContextCompat.checkSelfPermission(this, Manifest.permission.WRITE_EXTERNAL_STORAGE) != PackageManager.PERMISSION_GRANTED) need += Manifest.permission.WRITE_EXTERNAL_STORAGE
        if (need.isNotEmpty()) askPerm.launch(need.toTypedArray())
    }
    private fun pattern(c: Category) = Store.str("pattern_" + c.name, "{name}")
    private fun enqueue(jobs: List<Job>) {
        needPermissions()
        JobQueue.add(this, jobs)
        toast("В очереди: ${jobs.size}. Можно свернуть приложение — конвертация продолжится")
        nav.selectedItemId = R.id.t_queue
    }
    fun convert(c: Category) {
        val l = files[c]!!; if (l.isEmpty()) return
        Store.saveOpt(c, opt(c)); media0?.pause()
        if (mode[c] == "merge") {
            if (l.size < 2) { toast("Для объединения нужно хотя бы 2 файла"); return }
            enqueue(listOf(Job(if (c == Category.Video) JobKind.MergeVideo else JobKind.MergeAudio, c, l.toList(), cloneOpt(c), "{name}_объединено"))); return
        }
        if (mode[c] == "compress" && c == Category.Audio) { enqueue(l.map { Job(JobKind.Convert, c, listOf(it), audioFor(it), "{name}_сжато") }); return }
        if (mode[c] == "compress") { enqueue(l.map { Job(JobKind.Convert, c, listOf(it), cloneOpt(c), "{name}_сжато") }); return }
        if (c == Category.Video && vTarget != null) {
            enqueue(l.map { Job(JobKind.ExtractAudio, Category.Audio, listOf(it), AudioOpt(format = vTarget!!, bitrate = maxOf(192, vOpt.audioBitrate), normalize = vOpt.normalize, trimStart = vOpt.trimStart, trimEnd = vOpt.trimEnd), pattern(Category.Audio)) }); return
        }
        enqueue(l.map { f -> Job(JobKind.Convert, c, listOf(f), custom[f.uri] ?: cloneOpt(c), pattern(c)) })
    }
    private fun more(c: Category) {
        val l = files[c]!!
        val items = mutableListOf<Pair<String, () -> Unit>>()
        if (c == Category.Video || c == Category.Image) items += "Предпросмотр и сравнение" to { l.firstOrNull()?.let { preview(it, c) } ?: toast("Сначала добавьте файл") }
        if (c == Category.Video) {
            items += "Объединить в один" to { if (l.size < 2) toast("Нужно хотя бы 2 видео") else enqueue(listOf(Job(JobKind.MergeVideo, c, l.toList(), cloneOpt(c), "{name}_объединено"))) }
            items += "Извлечь звук (${extractFormat.uppercase()})" to { if (l.isEmpty()) toast("Сначала добавьте видео") else enqueue(l.map { Job(JobKind.ExtractAudio, Category.Audio, listOf(it), AudioOpt(format = extractFormat, bitrate = maxOf(192, vOpt.audioBitrate), normalize = vOpt.normalize, trimStart = vOpt.trimStart, trimEnd = vOpt.trimEnd), pattern(Category.Audio)) }) }
        }
        if (c == Category.Audio) items += "Объединить в один" to { if (l.size < 2) toast("Нужно хотя бы 2 файла") else enqueue(listOf(Job(JobKind.MergeAudio, c, l.toList(), cloneOpt(c), "{name}_объединено"))) }
        if (c == Category.Image) {
            items += "Создать GIF из изображений" to { if (l.isEmpty()) toast("Добавьте изображения") else enqueue(listOf(Job(JobKind.ImagesToGif, c, l.toList(), (cloneOpt(c) as ImageOpt).copy(format = "gif"), "{name}_анимация"))) }
            items += "Собрать PDF из изображений" to { if (l.isEmpty()) toast("Добавьте изображения") else enqueue(listOf(Job(JobKind.ImagesToPdf, c, l.toList(), (cloneOpt(c) as ImageOpt).copy(format = "pdf"), "{name}_альбом"))) }
        }
        if (c == Category.Document) items += "Собрать один PDF из изображений" to { val imgs = l.filter { it.ext in Formats.ImageIn }; if (imgs.isEmpty()) toast("Добавьте изображения") else enqueue(listOf(Job(JobKind.ImagesToPdf, Category.Document, imgs, dOpt.copy(format = "pdf"), "{name}_альбом"))) }
        items += "Шаблон имени файла: ${pattern(c)}" to { ui.input("Шаблон имени: {name}, {fmt}, {date}, {time}", pattern(c), numeric = false) { Store.set("pattern_" + c.name, it.ifBlank { "{name}" }) } }
        ui.dialog().setTitle("Ещё").setItems(items.map { it.first }.toTypedArray()) { _, i -> items[i].second() }.show()
    }

    // ---------------- preview / compare ----------------
    private fun preview(f: InFile, c: Category) {
        val dlgBox = ui.vbox(12)
        val info = ui.text("Готовлю пробный фрагмент с выбранными настройками…", 13f, R.color.muted)
        dlgBox.addView(info)
        val d = ui.dialog().setTitle("Предпросмотр").setView(dlgBox).setPositiveButton("Закрыть", null).show()
        val o = custom[f.uri] ?: cloneOpt(c)
        bg.execute {
            val dir = File(cacheDir, "preview").apply { deleteRecursively(); mkdirs() }
            val job = Job(JobKind.Convert, c, listOf(f), o)
            try {
                val orig = File(dir, "a.png"); val res = File(dir, "b.png"); var text: String
                if (c == Category.Video) {
                    val vo = o as VideoOpt; val mi = Engine.probe(this, f) ?: throw ConvertException("Файл не читается")
                    val t = vo.trimStart + maxOf(0.0, ((if (vo.trimEnd > vo.trimStart) vo.trimEnd else mi.duration) - vo.trimStart) / 2 - 1)
                    Engine.ff(job, listOf("-y", "-ss", Fmt.n(t), "-i", Engine.param(this, f), "-frames:v", "1", "-vf", "scale='min(1080,iw)':-2", orig.absolutePath), 0.0)
                    val po = vo.copy(trimStart = t, trimEnd = t + 2, splitMinutes = 0.0)
                    val cont = Ff.containers[po.format]!!; val sample = File(dir, "s." + cont.fileExt)
                    Engine.ff(job, Ff.videoArgs(job, po, Engine.param(this, f), mi, sample, dir, 2.0), 2.0)
                    Engine.ff(job, listOf("-y", "-i", sample.absolutePath, "-frames:v", "1", "-vf", "scale='min(1080,iw)':-2", res.absolutePath), 0.0)
                    val dur = (if (vo.trimEnd > vo.trimStart) vo.trimEnd else mi.duration) - vo.trimStart
                    val est = if (vo.mode == QualityMode.TargetSize) (vo.targetMb * 1048576).toLong() else (sample.length() / 2.0 * dur).toLong()
                    text = "Исходник: ${mi.summary}, ${Fmt.size(f.size)}\nПримерный результат: ${Fmt.size(est)} (по пробным 2 с)" + (job.note?.let { "\n$it" } ?: "")
                } else {
                    val io = o as ImageOpt
                    val inp = Engine.imageInput(this, f, dir)
                    Engine.ff(job, listOf("-y", "-i", inp, "-frames:v", "1", "-vf", "scale='min(1600,iw)':-2", "-update", "1", orig.absolutePath), 0.0)
                    val fmt = if (io.format in Ff.imageFormats) io.format else "png"
                    val conv = File(dir, "c." + Ff.imageFormats[fmt]!!.ext)
                    Engine.ff(job, Ff.imageArgs(io.copy(format = fmt), inp, conv, null), 0.0)
                    Engine.ff(job, listOf("-y", "-i", conv.absolutePath, "-frames:v", "1", "-vf", "scale='min(1600,iw)':-2", "-update", "1", res.absolutePath), 0.0)
                    text = "Исходник: ${Fmt.size(f.size)} → результат ${fmt.uppercase()}: ${Fmt.size(conv.length())}"
                }
                h.post { showCompare(dlgBox, orig, res, text + "\nДвигайте ползунок: слева исходник, справа результат.") }
            } catch (e: Exception) { ErrorLog.log("Предпросмотр", e); h.post { info.text = "Предпросмотр не удался: ${e.message}" } }
        }
    }
    private fun showCompare(box: LinearLayout, a: File, b: File, text: String) {
        box.removeAllViews()
        val ba = BitmapFactory.decodeFile(a.absolutePath); val bb = BitmapFactory.decodeFile(b.absolutePath)
        val frame = FrameLayout(this)
        val ivB = ImageView(this).apply { setImageBitmap(bb); adjustViewBounds = true; scaleType = ImageView.ScaleType.FIT_CENTER }
        val ivA = ImageView(this).apply { setImageBitmap(ba); adjustViewBounds = true; scaleType = ImageView.ScaleType.FIT_CENTER }
        frame.addView(ivB, FrameLayout.LayoutParams(-1, -2)); frame.addView(ivA, FrameLayout.LayoutParams(-1, -2))
        val s = Slider(this).apply { valueFrom = 0f; valueTo = 1f; value = 0.5f }
        fun clip() { val w = ivA.width; ivA.clipBounds = Rect(0, 0, (w * s.value).toInt(), ivA.height) }
        s.addOnChangeListener { _, _, _ -> clip() }; frame.post { clip() }
        box.addView(frame); box.addView(s); box.addView(ui.text(text, 12.5f, R.color.muted))
    }

    // ---------------- queue ----------------
    private var queueBox: LinearLayout? = null
    private var queueSig = ""
    private val ql: () -> Unit = { onQueue() }
    private fun onQueue() { if (page == "queue") refreshQueue() }
    private fun queuePage(): View {
        val sv = ScrollView(this); val box = ui.vbox(14); sv.addView(box); queueBox = box; queueSig = ""; refreshQueue(); return sv
    }
    private fun refreshQueue() {
        val box = queueBox ?: return
        val sig = JobQueue.jobs.joinToString { it.id + it.status } + JobQueue.paused
        if (sig != queueSig) {
            queueSig = sig; box.removeAllViews()
            val q = JobQueue
            val head = ui.card(ui.text("", 13f, R.color.muted).apply { tag = "sum" }, ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal).apply { tag = "all"; max = 1000; progressDrawable = ContextCompat.getDrawable(this@MainActivity, R.drawable.progress_grad); layoutParams = ui.lp(h = ui.dp(8), top = 8) })
            head.addView(ui.buttons(ui.button(if (q.paused) "▶ Дальше" else "⏸ Пауза") { q.setPaused(this@MainActivity, !q.paused); if (q.paused) toast("Пауза: текущие файлы доделаются, новые не начнутся") },
                ui.button("Отменить всё") { q.cancelAll() }))
            head.addView(ui.buttons(ui.button("Повторить") { q.retryFailed(this@MainActivity) }, ui.button("Очистить") { q.clearFinished() }))
            head.addView(ui.row("Одновременно", "${q.maxParallel}") { ui.choose("Сколько файлов одновременно", (1..4).map { "$it" }, q.maxParallel - 1) { q.maxParallel = it + 1; q.pump(this); queueSig = "" } })
            box.addView(head)
            if (q.jobs.isEmpty()) box.addView(ui.note("Очередь пуста. Добавьте файлы в разделах «Видео», «Аудио», «Фото», «Документы» или отправьте их в CONVER из Галереи («Поделиться»).").apply { gravity = Gravity.CENTER; setPadding(ui.dp(20), ui.dp(40), ui.dp(20), 0) })
            for (j in q.jobs.reversed()) {
                val card = ui.card().apply { tag = j.id }
                card.addView(ui.text(j.title, 14f).apply { maxLines = 2 })
                card.addView(ui.text(j.route + (j.note?.let { " · $it" } ?: ""), 12f, R.color.cyan).apply { tag = "route" })
                card.addView(ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal).apply { tag = "p"; max = 1000; progressDrawable = ContextCompat.getDrawable(this@MainActivity, R.drawable.progress_grad); layoutParams = ui.lp(h = ui.dp(6), top = 6) })
                card.addView(ui.text("", 12f, R.color.muted).apply { tag = "s" })
                card.setOnClickListener { if (j.status == JobStatus.Done && j.outputs.size == 1) viewResult(j.outputs[0], j.outputNames[0], j.inSize) else jobMenu(j) }
                card.setOnLongClickListener { jobMenu(j); true }
                box.addView(card)
            }
        }
        val q = JobQueue
        box.findViewWithTag<TextView>("sum")?.text = if (q.jobs.isEmpty()) "Нет заданий" else "Всего ${q.jobs.size} · готово ${q.jobs.count { it.status == JobStatus.Done }} · в работе ${q.running} · ждут ${q.jobs.count { it.status == JobStatus.Waiting }}" +
            (q.jobs.count { it.status == JobStatus.Failed }.let { if (it > 0) " · ошибок $it" else "" }) + (if (q.paused) " · ПАУЗА" else "") + " · ${(q.overall * 100).roundToInt()}%"
        box.findViewWithTag<ProgressBar>("all")?.progress = (q.overall * 1000).toInt()
        for (j in q.jobs) {
            val card = box.findViewWithTag<View>(j.id) ?: continue
            card.findViewWithTag<ProgressBar>("p")?.apply { isIndeterminate = j.status == JobStatus.Running && j.indeterminate; progress = if (j.status == JobStatus.Done) 1000 else (j.progress * 1000).toInt() }
            card.findViewWithTag<TextView>("s")?.apply { text = j.statusText; setTextColor(ui.col(when (j.status) { JobStatus.Done -> R.color.ok; JobStatus.Failed -> R.color.bad; else -> R.color.muted })) }
            card.findViewWithTag<TextView>("route")?.text = j.route + (j.note?.let { " · $it" } ?: "")
        }
    }
    private fun jobMenu(j: Job) {
        val items = mutableListOf<Pair<String, () -> Unit>>()
        if (j.outputs.isNotEmpty()) { j.outputs.forEachIndexed { i, u -> if (i < 6) items += "👁 Посмотреть" + (if (j.outputs.size > 1) " ${i + 1}" else "") to { viewResult(u, j.outputNames[i], j.inSize) } }; items += "Открыть в другом приложении" to { open(j.outputs[0], Saver.mime(j.outputNames[0].substringAfterLast('.'))) }; items += "Поделиться" to { share(j.outputs, j.outputNames) } }
        if (j.status == JobStatus.Failed || j.status == JobStatus.Canceled) items += "Повторить" to { JobQueue.retry(this, j) }
        if (j.status == JobStatus.Waiting || j.status == JobStatus.Running) items += "Отменить" to { JobQueue.cancel(j) }
        if (j.error != null) items += "Скопировать ошибку" to { copy(j.title + ": " + j.error) }
        if (j.status != JobStatus.Running && j.status != JobStatus.Waiting) items += "Убрать из списка" to { JobQueue.jobs.remove(j); JobQueue.changed() }
        ui.dialog().setTitle(j.title).setMessage(j.statusText + (if (j.outputNames.isNotEmpty()) "\n\nСохранено в Загрузки/CONVER/${Saver.sub(j.cat)}:\n" + j.outputNames.joinToString("\n") else ""))
            .setItems(items.map { it.first }.toTypedArray()) { _, i -> items[i].second() }.show()
    }

    // ---------------- history ----------------
    private fun historyPage(): View {
        val sv = ScrollView(this); val box = ui.vbox(14); sv.addView(box)
        val all = Store.history()
        box.addView(ui.hbox().apply { addView(ui.note("Записей: ${all.size}").apply { layoutParams = LinearLayout.LayoutParams(0, -2, 1f) }); addView(ui.button("Очистить") { ui.dialog().setTitle("Очистить историю?").setMessage("Сами файлы останутся.").setPositiveButton("Да") { _, _ -> Store.clearHistory(); show("history") }.setNegativeButton("Нет", null).show() }) })
        if (all.isEmpty()) box.addView(ui.note("Пока пусто"))
        for (r in all) {
            val card = ui.card(ui.text((if (r.status == "Done") "✓ " else if (r.status == "Failed") "✗ " else "— ") + r.title, 14f), ui.text(r.info, 12f, R.color.muted))
            card.setOnClickListener {
                val items = mutableListOf<Pair<String, () -> Unit>>()
                if (r.outputs.isNotEmpty()) { items += "Посмотреть" to { viewResult(Uri.parse(r.outputs[0]), r.names.firstOrNull() ?: r.title, r.sizeIn) }; items += "Открыть" to { open(Uri.parse(r.outputs[0]), Saver.mime(r.names.firstOrNull()?.substringAfterLast('.') ?: "")) }; items += "Поделиться" to { share(r.outputs.map { Uri.parse(it) }, r.names) } }
                items += "Удалить запись" to { Store.deleteHistory(r.id); show("history") }
                ui.dialog().setTitle(r.title).setItems(items.map { it.first }.toTypedArray()) { _, i -> items[i].second() }.show()
            }
            box.addView(card)
        }
        return sv
    }

    // ---------------- settings ----------------
    private fun settingsPage(): View {
        val sv = ScrollView(this); val box = ui.vbox(14); sv.addView(box)
        val tree = Store.outTree()
        box.addView(ui.card(ui.section("Куда сохранять"),
            ui.row("Папка", if (tree == null) "Загрузки/CONVER" else (DocumentFile.fromTreeUri(this, tree)?.name ?: "выбранная папка")) { pickOut.launch(null) },
            if (tree != null) ui.button("Вернуть «Загрузки/CONVER»") { Store.setOutTree(null); show("settings") } else null,
            ui.note("Оригиналы не изменяются: результат пишется во временную папку, проверяется и только потом сохраняется. Временные файлы удаляются.")))
        box.addView(ui.card(ui.section("Производительность"),
            ui.row("Одновременно файлов", "${JobQueue.maxParallel}") { ui.choose("Одновременно", (1..4).map { "$it" }, JobQueue.maxParallel - 1) { JobQueue.maxParallel = it + 1; show("settings") } },
            ui.note("Процессор: ${Runtime.getRuntime().availableProcessors()} ядер. Для видео лучше 1, для фото и аудио можно 2–3.\nАппаратные кодировщики: " + (Ff.encoders.filter { it.endsWith("_mediacodec") }.joinToString().ifEmpty { "нет — кодирует процессор" }))))
        box.addView(ui.card(ui.section("Движки"),
            ui.note("FFmpeg (FFmpegKit, GPL v3): ${Ff.encoders.size} кодировщиков — x264, x265, AV1 (libaom), VP8/VP9, Xvid, Theora, MP3 (LAME), Opus, Vorbis, AMR, WebP, JPEG 2000.\nAndroid: PDF, HEIC/HEIF, AVIF и DNG (чтение).\nВсё работает без интернета."),
            ui.button("Отчёт об ошибке") { report() }))
        return sv
    }

    private fun report() {
        val text = ErrorLog.report(this)
        ui.dialog().setTitle("Отчёт об ошибке").setMessage("Нажмите «Отправить» или «Копировать» и вставьте текст в чат с разработчиком — ошибку исправят.\n\n" + text.take(1500) + if (text.length > 1500) "…" else "")
            .setPositiveButton("Отправить") { _, _ -> copy(text); startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_SUBJECT, "CONVER: отчёт об ошибке").putExtra(Intent.EXTRA_TEXT, text), "Отправить отчёт")) }
            .setNeutralButton("Копировать") { _, _ -> copy(text) }.setNegativeButton("Очистить журнал") { _, _ -> ErrorLog.clear(); toast("Журнал очищен") }.show()
    }
    private fun about() {
        val v = try { packageManager.getPackageInfo(packageName, 0).versionName } catch (_: Exception) { "" }
        ui.dialog().setTitle("CONVER $v").setIcon(R.drawable.logo).setMessage("Универсальный конвертер видео, аудио, фото и PDF.\nДвижок FFmpeg (FFmpegKit, GPL v3).\n\nWord, Excel, PowerPoint и электронные книги — в CONVER для Windows.").setPositiveButton("OK", null).show()
    }
    fun viewResult(u: Uri, name: String, orig: Long = 0) {
        media0?.pause()
        Viewer(this, ui, { share(listOf(u), listOf(name)) }, { open(u, Saver.mime(name.substringAfterLast('.'))) }).show(u, name, orig)
    }
    private fun copy(s: String) { (getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager).setPrimaryClip(ClipData.newPlainText("CONVER", s)); toast("Скопировано") }
    private fun open(u: Uri, mime: String?) { try { startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(u, mime ?: "*/*").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)) } catch (e: Exception) { toast("Нет приложения, чтобы открыть этот файл") } }
    private fun share(uris: List<Uri>, names: List<String>) {
        val i = if (uris.size == 1) Intent(Intent.ACTION_SEND).putExtra(Intent.EXTRA_STREAM, uris[0]).setType(Saver.mime(names.firstOrNull()?.substringAfterLast('.') ?: ""))
                else Intent(Intent.ACTION_SEND_MULTIPLE).putParcelableArrayListExtra(Intent.EXTRA_STREAM, ArrayList(uris)).setType("*/*")
        startActivity(Intent.createChooser(i.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION), "Поделиться"))
    }

    /** used by the UI smoke test */
    fun tourShow(p: String) = when (p) { "home" -> nav.selectedItemId = R.id.t_home; "video" -> nav.selectedItemId = R.id.t_video; "audio" -> nav.selectedItemId = R.id.t_audio; "image" -> nav.selectedItemId = R.id.t_image; "queue" -> nav.selectedItemId = R.id.t_queue; else -> show(p) }
    fun tourAdd(uris: List<Uri>) = addUris(uris, null)
    fun tourView() { JobQueue.jobs.lastOrNull { it.status == JobStatus.Done && it.outputs.isNotEmpty() }?.let { viewResult(it.outputs[0], it.outputNames[0], it.inSize) } }
    fun tourCompress(c: Category) { startCompress(c); scroll?.post { scroll?.scrollTo(0, ui.dp(if (c == Category.Image) 330 else 300)) } }
    fun tourScroll(y: Int) { scroll?.scrollTo(0, ui.dp(y)) }
}
