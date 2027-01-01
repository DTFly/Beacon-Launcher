package dev.beacon.launcher.infrastructure.catalog

import dev.beacon.launcher.core.model.catalog.CatalogCategory
import dev.beacon.launcher.core.model.catalog.CatalogEntry
import dev.beacon.launcher.core.model.catalog.CatalogEntryKind
import dev.beacon.launcher.core.model.catalog.CatalogException
import dev.beacon.launcher.core.model.catalog.CatalogLoader
import dev.beacon.launcher.core.model.catalog.CatalogOrigin
import dev.beacon.launcher.core.model.catalog.CatalogQuery
import java.net.URLEncoder
import java.nio.charset.StandardCharsets
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive

internal class CurseForgeCatalogClient(
    private val http: CatalogHttpClient,
    private val endpoints: CatalogEndpoints,
    apiKey: String,
) {
    private val apiKey = apiKey.trim()

    suspend fun search(query: CatalogQuery, mirror: Boolean): List<CatalogEntry> {
        val parameters = buildList {
            add("gameId=432")
            add("classId=${query.category.curseForgeClassId()}")
            add("index=0")
            add("pageSize=24")
            add("sortField=2")
            add("sortOrder=desc")
            query.text.trim().takeIf(String::isNotEmpty)?.let { add("searchFilter=${encode(it)}") }
            query.minecraftVersion?.takeIf(String::isNotBlank)?.let { add("gameVersion=${encode(it)}") }
            if (query.category == CatalogCategory.MOD) {
                query.loader?.curseForgeType()?.let { add("modLoaderType=$it") }
            }
        }
        val root = http.getObject(
            url = "${base(mirror)}/mods/search?${parameters.joinToString("&")}",
            headers = headers(mirror),
        )
        val origin = if (mirror) CatalogOrigin.MCIM_CURSEFORGE else CatalogOrigin.CURSEFORGE
        return root.arrayOrNull("data").orEmpty().mapNotNull { element ->
            val item = element as? JsonObject ?: return@mapNotNull null
            val id = item.stringOrNull("id") ?: return@mapNotNull null
            val logo = item.objectOrNull("logo")
            CatalogEntry(
                id = id,
                kind = query.category.toEntryKind(),
                origin = origin,
                title = item.stringOrNull("name") ?: id,
                subtitle = item.stringOrNull("summary"),
                author = item.arrayOrNull("authors")?.firstOrNull()
                    ?.let { it as? JsonObject }
                    ?.stringOrNull("name"),
                iconUrl = logo?.stringOrNull("thumbnailUrl") ?: logo?.stringOrNull("url"),
                gameVersions = item.arrayOrNull("latestFilesIndexes").orEmpty().mapNotNull { index ->
                    (index as? JsonObject)?.stringOrNull("gameVersion")
                }.distinct(),
                loaders = item.arrayOrNull("latestFilesIndexes").orEmpty().mapNotNull { index ->
                    (index as? JsonObject)?.intOrNull("modLoader")
                        ?.let(::catalogLoaderFromCurseForge)
                }.distinct(),
                downloadCount = item.longOrNull("downloadCount"),
                updatedAt = item.stringOrNull("dateModified"),
            )
        }
    }

    suspend fun resolveFile(
        entry: CatalogEntry,
        query: CatalogQuery,
        mirror: Boolean,
    ): CatalogFile {
        val parameters = buildList {
            add("index=0")
            add("pageSize=20")
            query.minecraftVersion?.takeIf(String::isNotBlank)?.let { add("gameVersion=${encode(it)}") }
            if (query.category == CatalogCategory.MOD) {
                query.loader?.curseForgeType()?.let { add("modLoaderType=$it") }
            }
        }
        val root = http.getObject(
            url = "${base(mirror)}/mods/${encode(entry.id)}/files?${parameters.joinToString("&")}",
            headers = headers(mirror),
        )
        val files = root.arrayOrNull("data").orEmpty().mapNotNull { it as? JsonObject }
        val file = files.firstOrNull { it.intOrNull("releaseType") == 1 }
            ?: files.firstOrNull()
            ?: throw CatalogException("没有适用于当前版本和加载器的 CurseForge 文件")
        val fileId = file.requiredString("id", "CurseForge 文件")
        val directUrl = file.stringOrNull("downloadUrl") ?: run {
            val response = http.getObject(
                url = "${base(mirror)}/mods/${encode(entry.id)}/files/${encode(fileId)}/download-url",
                headers = headers(mirror),
            )
            response.stringOrNull("data")
                ?: throw CatalogException("CurseForge 文件没有可用下载地址")
        }
        val mirrorUrl = mirrorDownloadUrl(directUrl, endpoints.curseForgeDownloadMirror)
        val sources = if (mirror) {
            listOfNotNull(mirrorUrl, directUrl).distinct()
        } else {
            listOfNotNull(directUrl, mirrorUrl).distinct()
        }
        val sha1 = file.arrayOrNull("hashes")?.mapNotNull { it as? JsonObject }
            ?.firstOrNull { it.intOrNull("algo") == 1 }
            ?.stringOrNull("value")
        val fileName = safeCatalogFileName(
            file.stringOrNull("fileName") ?: "${entry.id}.jar",
            "${entry.id}.jar",
        )
        return CatalogFile(
            fileName = fileName,
            sources = sources,
            size = file.longOrNull("fileLength"),
            sha1 = sha1,
            label = entry.title,
        )
    }

    private fun base(mirror: Boolean): String =
        (if (mirror) endpoints.curseForgeMirrorApi else endpoints.curseForgeApi).trimEnd('/')

    private fun headers(mirror: Boolean): Map<String, String> {
        if (mirror) return emptyMap()
        if (apiKey.isBlank()) {
            throw CatalogException("未配置 CurseForge API Key；可以改用 MCIM 镜像")
        }
        return mapOf("x-api-key" to apiKey)
    }

    private fun encode(value: String): String = URLEncoder.encode(value, StandardCharsets.UTF_8)
}

private fun CatalogCategory.toEntryKind(): CatalogEntryKind = when (this) {
    CatalogCategory.MOD -> CatalogEntryKind.MOD
    CatalogCategory.MODPACK -> CatalogEntryKind.MODPACK
    CatalogCategory.RESOURCE_PACK -> CatalogEntryKind.RESOURCE_PACK
    CatalogCategory.SHADER_PACK -> CatalogEntryKind.SHADER_PACK
    CatalogCategory.DATA_PACK -> CatalogEntryKind.DATA_PACK
    CatalogCategory.MAP -> CatalogEntryKind.MAP
    CatalogCategory.VANILLA -> CatalogEntryKind.GAME_VERSION
}
