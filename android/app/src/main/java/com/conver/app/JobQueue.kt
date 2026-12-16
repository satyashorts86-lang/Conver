package com.conver.app

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.PowerManager
import androidx.core.app.NotificationCompat
import com.antonkarpenko.ffmpegkit.FFmpegKit
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.Executors

/** Batch queue: parallel jobs, pause (no new jobs start; running ones finish), cancel, retry. */
object JobQueue {
    val jobs = CopyOnWriteArrayList<Job>()
    var maxParallel: Int get() = Store.int("parallel", 1); set(v) = Store.setInt("parallel", v)
    @Volatile var paused = false
    private val pool = Executors.newCachedThreadPool()
    private val main = Handler(Looper.getMainLooper())
    val listeners = CopyOnWriteArrayList<() -> Unit>()
    var onFinished: ((Job) -> Unit)? = null

    fun changed() = main.post { listeners.forEach { it() } }
    val running get() = jobs.count { it.status == JobStatus.Running }
    val active get() = jobs.count { it.status == JobStatus.Running || it.status == JobStatus.Waiting }
    val overall: Double get() { val l = jobs.filter { it.status != JobStatus.Canceled }; return if (l.isEmpty()) 0.0 else l.sumOf { if (it.status == JobStatus.Done || it.status == JobStatus.Failed) 1.0 else it.progress } / l.size }

    fun add(c: Context, list: List<Job>) { jobs.addAll(list); ConvertService.start(c); pump(c) }

    @Synchronized fun pump(c: Context) {
        if (!paused) while (running < maxParallel) {
            val j = jobs.firstOrNull { it.status == JobStatus.Waiting } ?: break
            j.status = JobStatus.Running; j.started = System.currentTimeMillis(); j.progress = 0.0
            pool.execute {
                try { Engine.run(c.applicationContext, j); j.progress = 1.0; j.status = JobStatus.Done }
                catch (e: InterruptedException) { j.status = JobStatus.Canceled }
                catch (e: ConvertException) { j.error = e.message; j.status = JobStatus.Failed; ErrorLog.log("Ошибка: ${j.title} (${j.route}) — ${e.message}") }
                catch (e: Throwable) { if (j.canceled) j.status = JobStatus.Canceled else { j.error = e.message ?: e.javaClass.simpleName; j.status = JobStatus.Failed; ErrorLog.log("Сбой: ${j.title} (${j.route})", e) } }
                finally {
                    j.finished = System.currentTimeMillis(); j.speed = null
                    try { Store.addHistory(j) } catch (_: Exception) { }
                    main.post { onFinished?.invoke(j) }
                    pump(c); changed()
                }
            }
        }
        changed()
    }
    fun cancel(j: Job) {
        j.canceled = true
        if (j.status == JobStatus.Waiting) j.status = JobStatus.Canceled
        else if (j.status == JobStatus.Running && j.sessionId >= 0) FFmpegKit.cancel(j.sessionId)
        changed()
    }
    fun cancelAll() { jobs.filter { it.status == JobStatus.Waiting || it.status == JobStatus.Running }.forEach { cancel(it) } }
    fun retry(c: Context, j: Job) { if (j.status == JobStatus.Failed || j.status == JobStatus.Canceled) { j.reset(); ConvertService.start(c); pump(c) } }
    fun retryFailed(c: Context) { jobs.filter { it.status == JobStatus.Failed }.forEach { it.reset() }; ConvertService.start(c); pump(c) }
    fun clearFinished() { jobs.removeAll { it.status == JobStatus.Done || it.status == JobStatus.Canceled }; changed() }
    fun setPaused(c: Context, p: Boolean) { paused = p; if (!p) pump(c) else changed() }
}

/** Keeps converting when the app is in the background; shows progress in the notification. */
class ConvertService : Service() {
    private val h = Handler(Looper.getMainLooper())
    private var wake: PowerManager.WakeLock? = null
    private val tick = object : Runnable {
        override fun run() {
            val q = JobQueue
            if (q.active == 0) { finishNote(); stopSelf(); return }
            nm().notify(1, note("Конвертация: готово ${q.jobs.count { it.status == JobStatus.Done }} из ${q.jobs.size}" + (if (q.paused) " · пауза" else ""), (q.overall * 100).toInt(), true))
            h.postDelayed(this, 1000)
        }
    }
    override fun onBind(i: Intent?): IBinder? = null
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        channel()
        val n = note("Конвертация…", 0, true)
        if (Build.VERSION.SDK_INT >= 29) startForeground(1, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC) else startForeground(1, n)
        if (wake == null) wake = (getSystemService(POWER_SERVICE) as PowerManager).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "conver:convert").apply { acquire(6 * 3600_000L) }
        h.removeCallbacks(tick); h.post(tick)
        return START_NOT_STICKY
    }
    override fun onDestroy() { h.removeCallbacks(tick); try { wake?.release() } catch (_: Exception) { }; super.onDestroy() }
    private fun nm() = getSystemService(NOTIFICATION_SERVICE) as NotificationManager
    private fun channel() { if (Build.VERSION.SDK_INT >= 26) nm().createNotificationChannel(NotificationChannel("conv", "Конвертация", NotificationManager.IMPORTANCE_LOW)) }
    private fun note(text: String, p: Int, ongoing: Boolean): Notification {
        val pi = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java).putExtra("tab", "queue").addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        return NotificationCompat.Builder(this, "conv").setSmallIcon(R.drawable.ic_queue).setContentTitle("CONVER").setContentText(text)
            .setProgress(if (ongoing) 100 else 0, p, false).setOngoing(ongoing).setOnlyAlertOnce(true).setContentIntent(pi).build()
    }
    private fun finishNote() {
        stopForeground(STOP_FOREGROUND_REMOVE)
        val ok = JobQueue.jobs.count { it.status == JobStatus.Done }; val bad = JobQueue.jobs.count { it.status == JobStatus.Failed }
        if (ok + bad > 0) nm().notify(2, note(if (bad == 0) "Готово: $ok · Загрузки/CONVER" else "Готово: $ok, с ошибками: $bad", 0, false))
    }
    companion object {
        fun start(c: Context) {
            val i = Intent(c, ConvertService::class.java)
            try { if (Build.VERSION.SDK_INT >= 26) c.startForegroundService(i) else c.startService(i) } catch (e: Exception) { ErrorLog.log("Служба не запустилась", e) }
        }
    }
}
