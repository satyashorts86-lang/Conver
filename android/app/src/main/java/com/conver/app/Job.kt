package com.conver.app

import android.net.Uri
import java.util.UUID

enum class JobKind { Convert, MergeVideo, MergeAudio, ExtractAudio, ImagesToGif, ImagesToPdf }
enum class JobStatus { Waiting, Running, Done, Failed, Canceled }

class Job(val kind: JobKind, val cat: Category, val inputs: List<InFile>, val options: Any, val pattern: String = "{name}") {
    val id: String = UUID.randomUUID().toString()
    @Volatile var status = JobStatus.Waiting
    @Volatile var progress = 0.0
    @Volatile var indeterminate = false
    @Volatile var error: String? = null
    @Volatile var note: String? = null
    @Volatile var speed: String? = null
    @Volatile var sessionId: Long = -1
    @Volatile var canceled = false
    val outputs = mutableListOf<Uri>()
    val outputNames = mutableListOf<String>()
    var outSize = 0L
    var started = 0L; var finished = 0L
    val inSize get() = inputs.sumOf { it.size }

    val format: String get() = when (options) { is VideoOpt -> options.format; is AudioOpt -> options.format; is ImageOpt -> options.format; is DocOpt -> options.format; else -> "" }
    val title: String get() = when (kind) {
        JobKind.MergeVideo -> "Объединение видео (${inputs.size})"; JobKind.MergeAudio -> "Объединение аудио (${inputs.size})"
        JobKind.ImagesToGif -> "GIF из изображений (${inputs.size})"; JobKind.ImagesToPdf -> "PDF из изображений (${inputs.size})"
        JobKind.ExtractAudio -> "Звук из " + inputs[0].name; else -> inputs[0].name
    }
    val route: String get() = (if (inputs.size > 1) "${inputs.size} файлов" else inputs[0].ext.uppercase()) + " → " + (if (format == "alac") "ALAC" else format.uppercase())
    val statusText: String get() = when (status) {
        JobStatus.Waiting -> "В очереди"
        JobStatus.Running -> if (indeterminate) "Конвертация…" else "${(progress * 100).toInt()}%" + (speed?.let { " · $it" } ?: "")
        JobStatus.Done -> "Готово · ${Fmt.size(outSize)}" + (if (inSize > 0 && outSize > 0) " (${outSize * 100 / inSize}% от исходного)" else "")
        JobStatus.Failed -> "Ошибка: $error"
        JobStatus.Canceled -> "Отменено"
    }
    fun reset() { status = JobStatus.Waiting; progress = 0.0; error = null; note = null; speed = null; canceled = false; outputs.clear(); outputNames.clear(); outSize = 0 }
}
