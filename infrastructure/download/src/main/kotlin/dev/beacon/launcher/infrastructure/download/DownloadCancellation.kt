package dev.beacon.launcher.infrastructure.download

import java.util.concurrent.atomic.AtomicBoolean

class DownloadCancellation {
    private val cancelled = AtomicBoolean(false)

    fun cancel() {
        cancelled.set(true)
    }

    fun isCancelled(): Boolean = cancelled.get()
}
