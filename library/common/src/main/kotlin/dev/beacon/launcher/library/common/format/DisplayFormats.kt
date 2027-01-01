package dev.beacon.launcher.library.common.format

import java.text.NumberFormat
import java.time.Instant
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

object DisplayFormats {
    private val DATE_TIME = DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm")
        .withZone(ZoneId.systemDefault())
    private val INTEGER = NumberFormat.getIntegerInstance(Locale.US)

    fun dateTime(raw: String?): String? {
        if (raw.isNullOrBlank()) return null
        val instant = runCatching { Instant.parse(raw) }.getOrNull()
            ?: runCatching { OffsetDateTime.parse(raw).toInstant() }.getOrNull()
            ?: return null
        return DATE_TIME.format(instant)
    }

    @Synchronized
    fun integer(value: Long): String = INTEGER.format(value)
}
