package dev.beacon.launcher.infrastructure.download

open class DownloadException(
    message: String,
    cause: Throwable? = null,
) : RuntimeException(message, cause)

class DownloadCancelledException : DownloadException("下载已取消")
