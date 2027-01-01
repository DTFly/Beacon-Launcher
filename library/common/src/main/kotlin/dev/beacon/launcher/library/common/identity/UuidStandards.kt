package dev.beacon.launcher.library.common.identity

import java.util.UUID

object UuidStandards {
    fun parse(raw: String): UUID? {
        val normalized = raw.replace("-", "").lowercase()
        if (normalized.length != 32 || normalized.any { it !in "0123456789abcdef" }) {
            return null
        }
        val canonical = "${normalized.substring(0, 8)}-${normalized.substring(8, 12)}-" +
            "${normalized.substring(12, 16)}-${normalized.substring(16, 20)}-" +
            normalized.substring(20, 32)
        return runCatching { UUID.fromString(canonical) }.getOrNull()
    }

    fun canonicalize(raw: String): String? = parse(raw)?.toString()
}
