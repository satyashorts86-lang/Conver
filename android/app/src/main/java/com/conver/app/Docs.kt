package com.conver.app

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.pdf.PdfDocument
import android.graphics.pdf.PdfRenderer
import android.net.Uri
import android.os.ParcelFileDescriptor
import android.text.Layout
import android.text.StaticLayout
import android.text.TextPaint
import java.io.File
import java.nio.charset.Charset

/** PDF ↔ images and TXT → PDF with Android's own PDF engine (no extra libraries). */
object Docs {
    fun pdfToImages(c: Context, uri: Uri, outDir: File, fmt: String, dpi: Int, job: Job): List<File> {
        val pfd = open(c, uri)
        val out = mutableListOf<File>()
        PdfRenderer(pfd).use { r ->
            if (r.pageCount == 0) throw ConvertException("В PDF нет страниц")
            for (i in 0 until r.pageCount) {
                if (job.canceled) throw InterruptedException()
                r.openPage(i).use { p ->
                    val scale = dpi.coerceIn(36, 600) / 72f
                    var w = (p.width * scale).toInt(); var h = (p.height * scale).toInt()
                    val maxSide = 8000; if (w > maxSide || h > maxSide) { val k = maxSide.toFloat() / maxOf(w, h); w = (w * k).toInt(); h = (h * k).toInt() }
                    val bmp = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888); bmp.eraseColor(Color.WHITE)
                    p.render(bmp, null, null, PdfRenderer.Page.RENDER_MODE_FOR_PRINT)
                    val f = File(outDir, "out_стр-%03d.%s".format(i + 1, fmt))
                    f.outputStream().use { bmp.compress(if (fmt == "png") Bitmap.CompressFormat.PNG else Bitmap.CompressFormat.JPEG, 92, it) }
                    bmp.recycle(); out += f
                }
                job.progress = (i + 1.0) / r.pageCount
            }
        }
        return out
    }

    /** images must already be decodable PNG/JPG files */
    fun imagesToPdf(images: List<File>, out: File, dpi: Int, job: Job) {
        val doc = PdfDocument()
        try {
            images.forEachIndexed { i, f ->
                if (job.canceled) throw InterruptedException()
                val opts = BitmapFactory.Options().apply { inJustDecodeBounds = true }; BitmapFactory.decodeFile(f.absolutePath, opts)
                var sample = 1; while (opts.outWidth / sample > 5000 || opts.outHeight / sample > 5000) sample *= 2
                val bmp = BitmapFactory.decodeFile(f.absolutePath, BitmapFactory.Options().apply { inSampleSize = sample }) ?: throw ConvertException("Не читается изображение №${i + 1}")
                val d = if (dpi > 0) dpi else 150
                val pw = (bmp.width * 72f / d).toInt().coerceAtLeast(10); val ph = (bmp.height * 72f / d).toInt().coerceAtLeast(10)
                val page = doc.startPage(PdfDocument.PageInfo.Builder(pw, ph, i + 1).create())
                page.canvas.drawColor(Color.WHITE)
                page.canvas.drawBitmap(bmp, null, android.graphics.Rect(0, 0, pw, ph), Paint(Paint.FILTER_BITMAP_FLAG))
                doc.finishPage(page); bmp.recycle()
                job.progress = (i + 1.0) / images.size
            }
            out.outputStream().use { doc.writeTo(it) }
        } finally { doc.close() }
    }

    fun txtToPdf(c: Context, uri: Uri, out: File, job: Job) {
        val bytes = c.contentResolver.openInputStream(uri)?.use { it.readBytes() } ?: throw ConvertException("Файл не читается")
        var text = String(bytes, Charsets.UTF_8)
        if (text.contains('�')) text = String(bytes, Charset.forName("windows-1251"))
        text = text.removePrefix("﻿")
        val pw = 595; val ph = 842; val margin = 56
        val paint = TextPaint(Paint.ANTI_ALIAS_FLAG).apply { textSize = 11f; color = Color.BLACK }
        val layout = StaticLayout.Builder.obtain(text, 0, text.length, paint, pw - 2 * margin).setAlignment(Layout.Alignment.ALIGN_NORMAL).setLineSpacing(2f, 1f).build()
        val doc = PdfDocument()
        try {
            var line = 0; var pageNo = 1
            val usable = ph - 2 * margin
            while (line < layout.lineCount || pageNo == 1) {
                val page = doc.startPage(PdfDocument.PageInfo.Builder(pw, ph, pageNo).create())
                val top = if (line < layout.lineCount) layout.getLineTop(line) else 0
                var last = line
                while (last < layout.lineCount && layout.getLineBottom(last) - top <= usable) last++
                if (last == line && line < layout.lineCount) last = line + 1
                val cv: Canvas = page.canvas
                cv.save(); cv.translate(margin.toFloat(), (margin - top).toFloat())
                cv.clipRect(0, top, pw - 2 * margin, if (last > 0) layout.getLineBottom(last - 1) else top)
                layout.draw(cv); cv.restore()
                doc.finishPage(page); pageNo++; line = last
                if (layout.lineCount == 0) break
                job.progress = line.toDouble() / maxOf(1, layout.lineCount)
            }
            out.outputStream().use { doc.writeTo(it) }
        } finally { doc.close() }
    }

    private fun open(c: Context, uri: Uri): ParcelFileDescriptor =
        if (uri.scheme == "file") ParcelFileDescriptor.open(File(uri.path!!), ParcelFileDescriptor.MODE_READ_ONLY)
        else c.contentResolver.openFileDescriptor(uri, "r") ?: throw ConvertException("PDF не открывается")

    // ---------- DPI for JPEG (JFIF) and PNG (pHYs) ----------
    fun setDpi(f: File, dpi: Int) {
        if (dpi <= 0) return
        val b = f.readBytes()
        when {
            b.size > 4 && b[0] == 0xFF.toByte() && b[1] == 0xD8.toByte() -> {
                if (b.size > 18 && b[2] == 0xFF.toByte() && b[3] == 0xE0.toByte() && String(b, 6, 4, Charsets.US_ASCII) == "JFIF") {
                    b[13] = 1; b[14] = (dpi shr 8).toByte(); b[15] = dpi.toByte(); b[16] = (dpi shr 8).toByte(); b[17] = dpi.toByte(); f.writeBytes(b)
                } else {
                    val app0 = byteArrayOf(0xFF.toByte(), 0xE0.toByte(), 0, 16, 'J'.code.toByte(), 'F'.code.toByte(), 'I'.code.toByte(), 'F'.code.toByte(), 0, 1, 2, 1,
                        (dpi shr 8).toByte(), dpi.toByte(), (dpi shr 8).toByte(), dpi.toByte(), 0, 0)
                    f.writeBytes(b.copyOfRange(0, 2) + app0 + b.copyOfRange(2, b.size))
                }
            }
            b.size > 33 && String(b, 1, 3, Charsets.US_ASCII) == "PNG" -> {
                val ppm = Math.round(dpi / 0.0254).toInt()
                val data = java.nio.ByteBuffer.allocate(9).putInt(ppm).putInt(ppm).put(1).array()
                val type = "pHYs".toByteArray(Charsets.US_ASCII)
                val crc = java.util.zip.CRC32().apply { update(type); update(data) }.value.toInt()
                val chunk = java.nio.ByteBuffer.allocate(21).putInt(9).put(type).put(data).putInt(crc).array()
                val idx = indexOf(b, type)
                if (idx > 4) { System.arraycopy(chunk, 0, b, idx - 4, 21); f.writeBytes(b) }
                else f.writeBytes(b.copyOfRange(0, 33) + chunk + b.copyOfRange(33, b.size))
            }
        }
    }
    private fun indexOf(b: ByteArray, p: ByteArray): Int { outer@ for (i in 0..b.size - p.size) { for (j in p.indices) if (b[i + j] != p[j]) continue@outer; return i }; return -1 }
}
