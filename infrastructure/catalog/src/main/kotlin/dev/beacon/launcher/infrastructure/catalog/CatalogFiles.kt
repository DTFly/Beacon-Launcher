package dev.beacon.launcher.infrastructure.catalog

import java.net.URI

internal data class CatalogFile(
    val fileName: String,
    val sources: List<String>,
    val size: Long?,
    val sha1: String? = null,
    val sha256: String? = null,
    val label: String,
)

internal fun mirrorDownloadUrl(original: String, mirrorRoot: String): String? {
    val uri = runCatching { URI.create(original) }.getOrNull() ?: return null
    if (uri.host.isNullOrBlank()) return null
    val query = uri.rawQuery?.let { "?$it" }.orEmpty()
    val root = mirrorRoot.trimEnd('/')
    return "$root${uri.rawPath.orEmpty()}$query"
}

internal fun safeCatalogFileName(raw: String, fallback: String): String {
    val baseName = raw.substringAfterLast('/').substringAfterLast('\\').trim()
    val cleaned = baseName.map { character ->
        if (character in "<>:\"/\\|?*") '_' else character
    }.joinToString("").trimEnd('.', ' ')
    return cleaned.ifBlank { fallback }
}
