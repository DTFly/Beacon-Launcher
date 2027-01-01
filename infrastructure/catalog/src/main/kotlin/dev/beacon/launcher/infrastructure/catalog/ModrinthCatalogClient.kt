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

internal class ModrinthCatalogClient(
    private val http: CatalogHttpClient,
    private val endpoints: CatalogEndpoints,
) {
    suspend fun search(
        query: CatalogQuery,
        mirror: Boolean,
    ): List<CatalogEntry> {
        val projectType = query.category.modrinthProjectType()
            ?: throw CatalogException("Modrinth 没有地图分类，请改用 CurseForge 或 MCIM")
        val facets = buildList {
            add(listOf("project_type:$projectType"))
            query.minecraftVersion?.takeIf(String::isNotBlank)?.let { version ->
                add(listOf("versions:$version"))
            }
            if (query.category == CatalogCategory.MOD) {
                query.loader?.modrinthName()?.let { loader -> add(listOf("categories:$loader")) }
            }
        }.joinToString(",") { group ->
            group.joinToString(",", prefix = "[", postfix = "]") { value ->
                "\"${value.replace("\\", "\\\\").replace("\"", "\\\"")}\""
            }
        }
        val base = if (mirror) endpoints.modrinthMirrorApi else endpoints.modrinthApi
        val url = buildString {
            append(base.trimEnd('/')).append("/search?query=").append(encode(query.text))
            append("&facets=").append(encode(facets))
            append("&limit=24&index=relevance")
        }
        val root = http.getObject(url)
        val origin = if (mirror) CatalogOrigin.MCIM_MODRINTH else CatalogOrigin.MODRINTH
        return root.arrayOrNull("hits").orEmpty().mapNotNull { element ->
            val item = element as? JsonObject ?: return@mapNotNull null
            val id = item.stringOrNull("project_id") ?: item.stringOrNull("slug") ?: return@mapNotNull null
            CatalogEntry(
                id = id,
                kind = query.category.toEntryKind(),
                origin = origin,
                title = item.stringOrNull("title") ?: id,
                subtitle = item.stringOrNull("description"),
                author = item.stringOrNull("author"),
                iconUrl = item.stringOrNull("icon_url"),
                versionLabel = item.stringOrNull("latest_version"),
                gameVersions = item.arrayOrNull("versions").stringList(),
                loaders = item.arrayOrNull("categories").stringList()
                    .mapNotNull(::catalogLoaderFromModrinth),
                downloadCount = item.longOrNull("downloads"),
                updatedAt = item.stringOrNull("date_modified"),
            )
        }
    }

    suspend fun resolveFile(
        entry: CatalogEntry,
        query: CatalogQuery,
        mirror: Boolean,
    ): CatalogFile {
        val base = if (mirror) endpoints.modrinthMirrorApi else endpoints.modrinthApi
        val parameters = buildList {
            if (query.category == CatalogCategory.MOD) {
                query.loader?.modrinthName()?.let { loader ->
                    add("loaders=${encode("[\"$loader\"]")}")
                }
            }
            query.minecraftVersion?.takeIf(String::isNotBlank)?.let { version ->
                add("game_versions=${encode("[\"${version.replace("\"", "\\\"")}\"]")}")
            }
        }
        val suffix = if (parameters.isEmpty()) "" else "?${parameters.joinToString("&")}"
        val versions = http.getJson("${base.trimEnd('/')}/project/${encode(entry.id)}/version$suffix")
            as? JsonArray
            ?: throw CatalogException("Modrinth 版本接口返回格式无效")
        val version = versions.mapNotNull { it as? JsonObject }
            .firstOrNull { item ->
                val gameVersions = item.arrayOrNull("game_versions").stringList()
                val loaders = item.arrayOrNull("loaders").stringList()
                (query.minecraftVersion.isNullOrBlank() || query.minecraftVersion in gameVersions) &&
                    (query.category != CatalogCategory.MOD ||
                        query.loader?.modrinthName()?.let { it in loaders } != false)
            }
            ?: throw CatalogException("没有适用于当前版本和加载器的 Modrinth 文件")
        val files = version.arrayOrNull("files").orEmpty().mapNotNull { it as? JsonObject }
        val file = files.firstOrNull { (it["primary"] as? JsonPrimitive)?.content?.toBoolean() == true }
            ?: files.firstOrNull()
            ?: throw CatalogException("Modrinth 版本没有可下载文件")
        val url = file.requiredString("url", "Modrinth 文件")
        val hashes = file.objectOrNull("hashes")
        val mirrorUrl = mirrorDownloadUrl(url, endpoints.modrinthDownloadMirror)
        val sources = if (mirror) {
            listOfNotNull(mirrorUrl, url).distinct()
        } else {
            listOfNotNull(url, mirrorUrl).distinct()
        }
        return CatalogFile(
            fileName = safeCatalogFileName(
                file.stringOrNull("filename") ?: "${entry.id}.jar",
                "${entry.id}.jar",
            ),
            sources = sources,
            size = file.longOrNull("size"),
            sha1 = hashes?.stringOrNull("sha1"),
            sha256 = null,
            label = "${entry.title} ${version.stringOrNull("version_number").orEmpty()}".trim(),
        )
    }

    private fun encode(value: String): String = URLEncoder.encode(value, StandardCharsets.UTF_8)
}

private fun JsonArray?.stringList(): List<String> =
    this?.mapNotNull { element -> (element as? JsonPrimitive)?.content?.takeIf(String::isNotBlank) }.orEmpty()

private fun CatalogCategory.toEntryKind(): CatalogEntryKind = when (this) {
    CatalogCategory.MOD -> CatalogEntryKind.MOD
    CatalogCategory.MODPACK -> CatalogEntryKind.MODPACK
    CatalogCategory.RESOURCE_PACK -> CatalogEntryKind.RESOURCE_PACK
    CatalogCategory.SHADER_PACK -> CatalogEntryKind.SHADER_PACK
    CatalogCategory.DATA_PACK -> CatalogEntryKind.DATA_PACK
    CatalogCategory.MAP -> CatalogEntryKind.MAP
    CatalogCategory.VANILLA -> CatalogEntryKind.GAME_VERSION
}
