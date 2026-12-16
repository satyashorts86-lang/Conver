package com.conver.app

import android.app.Application
import android.content.ContentValues
import android.content.Context
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper
import android.net.Uri
import android.os.Build
import com.google.gson.Gson
import com.google.gson.reflect.TypeToken
import java.io.File
import java.io.PrintWriter
import java.io.StringWriter
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

class App : Application() {
    override fun onCreate() {
        super.onCreate(); ctx = this
        val prev = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { t, e -> ErrorLog.log("СБОЙ приложения (${t.name})", e); prev?.uncaughtException(t, e) }
        try { Engine.tempRoot(this).deleteRecursively() } catch (_: Exception) { }
        Thread { try { Ff.encoders = Caps.encoders() } catch (_: Throwable) { } }.start()
    }
    companion object { lateinit var ctx: Context }
}

object Caps {
    /** encoders really present in this FFmpeg build */
    fun encoders(): Set<String> {
        val s = com.antonkarpenko.ffmpegkit.FFmpegKit.executeWithArguments(arrayOf("-hide_banner", "-encoders"))
        return (s.output ?: "").lines().mapNotNull { l -> l.trim().split(Regex("\\s+")).getOrNull(1) }.toSet()
    }
}

data class HistoryRow(val id: Long, val time: Long, val title: String, val route: String, val status: String, val error: String?, val outputs: List<String>, val names: List<String>, val sizeIn: Long, val sizeOut: Long, val secs: Double) {
    val info get() = SimpleDateFormat("dd.MM.yyyy HH:mm", Locale("ru")).format(Date(time)) + " · $route · " +
        when (status) { "Done" -> "${Fmt.size(sizeIn)} → ${Fmt.size(sizeOut)} · ${Fmt.n(Math.round(secs * 10) / 10.0)} с"; "Failed" -> "Ошибка: $error"; else -> "Отменено" }
}

object Store {
    private val p get() = App.ctx.getSharedPreferences("conver", Context.MODE_PRIVATE)
    private val gson = Gson()
    fun str(k: String, d: String) = p.getString(k, d) ?: d
    fun set(k: String, v: String) = p.edit().putString(k, v).apply()
    fun int(k: String, d: Int) = p.getInt(k, d)
    fun setInt(k: String, v: Int) = p.edit().putInt(k, v).apply()
    fun <T> opt(cat: Category, cls: Class<T>, def: T): T = try { gson.fromJson(p.getString("opt_" + cat.name, null), cls) ?: def } catch (_: Exception) { def }
    fun saveOpt(cat: Category, o: Any) = p.edit().putString("opt_" + cat.name, gson.toJson(o)).apply()
    fun toJson(o: Any): String = gson.toJson(o)
    fun <T> fromJson(s: String, cls: Class<T>): T = gson.fromJson(s, cls)
    fun outTree(): Uri? = p.getString("outTree", null)?.let { Uri.parse(it) }
    fun setOutTree(u: Uri?) = p.edit().putString("outTree", u?.toString()).apply()

    // user profiles: name -> json, per category
    fun profiles(cat: Category): MutableMap<String, String> = try { gson.fromJson(p.getString("prof_" + cat.name, null), object : TypeToken<LinkedHashMap<String, String>>() {}.type) ?: LinkedHashMap() } catch (_: Exception) { LinkedHashMap() }
    fun saveProfiles(cat: Category, m: Map<String, String>) = p.edit().putString("prof_" + cat.name, gson.toJson(m)).apply()

    private val db by lazy {
        object : SQLiteOpenHelper(App.ctx, "conver.db", null, 1) {
            override fun onCreate(d: SQLiteDatabase) = d.execSQL("CREATE TABLE history(id INTEGER PRIMARY KEY AUTOINCREMENT, t INTEGER, title TEXT, route TEXT, status TEXT, error TEXT, outs TEXT, names TEXT, sin INTEGER, sout INTEGER, secs REAL)")
            override fun onUpgrade(d: SQLiteDatabase, a: Int, b: Int) {}
        }.writableDatabase
    }
    fun addHistory(j: Job) {
        db.insert("history", null, ContentValues().apply {
            put("t", System.currentTimeMillis()); put("title", j.title); put("route", j.route); put("status", j.status.name); put("error", j.error)
            put("outs", j.outputs.joinToString("|")); put("names", j.outputNames.joinToString("|")); put("sin", j.inSize); put("sout", j.outSize)
            put("secs", if (j.finished > j.started) (j.finished - j.started) / 1000.0 else 0.0)
        })
    }
    fun history(): List<HistoryRow> = db.rawQuery("SELECT id,t,title,route,status,error,outs,names,sin,sout,secs FROM history ORDER BY id DESC LIMIT 500", null).use { c ->
        buildList { while (c.moveToNext()) add(HistoryRow(c.getLong(0), c.getLong(1), c.getString(2), c.getString(3), c.getString(4), c.getString(5),
            (c.getString(6) ?: "").split('|').filter { it.isNotEmpty() }, (c.getString(7) ?: "").split('|').filter { it.isNotEmpty() }, c.getLong(8), c.getLong(9), c.getDouble(10))) }
    }
    fun deleteHistory(id: Long) { db.delete("history", "id=?", arrayOf(id.toString())) }
    fun clearHistory() { db.delete("history", null, null) }
}

object ErrorLog {
    private val f get() = File(App.ctx.filesDir, "errors.log")
    private val df = SimpleDateFormat("dd.MM.yyyy HH:mm:ss", Locale.ROOT)
    fun log(msg: String, t: Throwable? = null) {
        try {
            val sb = StringBuilder("[${df.format(Date())}] $msg\n")
            if (t != null) { val sw = StringWriter(); t.printStackTrace(PrintWriter(sw)); sb.append(sw.toString().take(4000)).append('\n') }
            if (f.length() > 300_000) f.writeText(f.readText().takeLast(150_000))
            f.appendText(sb.toString())
        } catch (_: Throwable) { }
    }
    fun clear() { f.delete() }
    fun report(c: Context): String {
        val v = try { c.packageManager.getPackageInfo(c.packageName, 0).versionName } catch (_: Exception) { "?" }
        val log = try { if (f.exists()) f.readText().takeLast(12000) else "" } catch (_: Exception) { "" }
        val failed = JobQueue.jobs.filter { it.status == JobStatus.Failed }.joinToString("\n") { "✗ ${it.title} (${it.route}): ${it.error}" }
        return "ОТЧЁТ ОБ ОШИБКЕ — CONVER $v (Android)\n" +
            "Устройство: ${Build.MANUFACTURER} ${Build.MODEL}, Android ${Build.VERSION.RELEASE} (API ${Build.VERSION.SDK_INT}), ${Build.SUPPORTED_ABIS.joinToString()}\n" +
            "Кодировщиков FFmpeg: ${Ff.encoders.size}, аппаратные: ${Ff.encoders.filter { it.endsWith("_mediacodec") }.joinToString().ifEmpty { "нет" }}\n" +
            (if (failed.isNotEmpty()) "\n--- Ошибки в очереди ---\n$failed\n" else "") +
            "\n--- Журнал ошибок ---\n" + log.ifBlank { "(ошибок не записано)" }
    }
}
