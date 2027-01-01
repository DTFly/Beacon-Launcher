package dev.beacon.launcher.infrastructure.catalog

import dev.beacon.launcher.core.model.catalog.CatalogCategory
import dev.beacon.launcher.core.model.catalog.CatalogEntry
import dev.beacon.launcher.core.model.catalog.CatalogEntryKind
import dev.beacon.launcher.core.model.catalog.CatalogException
import dev.beacon.launcher.core.model.catalog.CatalogLoader
import dev.beacon.launcher.core.model.catalog.CatalogOrigin
import dev.beacon.launcher.core.model.catalog.CatalogQuery
import dev.beacon.launcher.core.model.catalog.CatalogSearchResult
import java.net.URLEncoder
import java.nio.charset.StandardCharsets
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject

internal data class MinecraftVersionArtifact(
    val id: String,
    val url: String,
    val sha1: String,
    val size: Long? = null,
)

internal data class LoaderArtifact(
    val loader: CatalogLoader,
    val minecraftVersion: String,
    val loaderVersion: String,
    val installer: CatalogFile,
)

internal class MinecraftCatalogClient(
    private val http: CatalogHttpClient,
    private val endpoints: CatalogEndpoints,
) {
    suspend fun search(query: CatalogQuery): CatalogSearchResult {
        require(query.category == CatalogCategory.VANILLA) { "原版目录只能用于原版页面" }
        val loader = query.loader ?: CatalogLoader.VANILLA
        if (loader == CatalogLoader.VANILLA) {
            return CatalogSearchResult(searchVanilla(query.text))
        }
        val minecraftVersion = query.minecraftVersion?.takeIf(String::isNotBlank)
            ?: return CatalogSearchResult(
                entries = emptyList(),
                notices = listOf("先选择一个已安装实例，才能确定加载器对应的 Minecraft 版本"),
            )
        val entries = when (loader) {
            CatalogLoader.FORGE -> searchForge(minecraftVersion, query.text)
            CatalogLoader.NEOFORGE -> searchNeoForge(minecraftVersion, query.text)
            CatalogLoader.FABRIC -> searchFabric(minecraftVersion, query.text)
            CatalogLoader.QUILT -> searchQuilt(minecraftVersion, query.text)
            CatalogLoader.VANILLA -> error("handled above")
        }
        return CatalogSearchResult(entries)
    }

    suspend fun resolveVersion(id: String): MinecraftVersionArtifact {
        val root = loadVersionManifest().first
        val version = root.arrayOrNull("versions").orEmpty()
            .mapNotNull { it as? JsonObject }
            .firstOrNull { it.stringOrNull("id") == id }
            ?: throw CatalogException("BMCLAPI 版本清单中找不到 Minecraft $id")
        return MinecraftVersionArtifact(
            id = id,
            url = version.requiredString("url", "Minecraft 版本清单"),
            sha1 = version.requiredString("sha1", "Minecraft 版本清单"),
        )
    }

    suspend fun resolveLoader(
        loader: CatalogLoader,
        minecraftVersion: String,
        loaderVersion: String,
    ): LoaderArtifact = when (loader) {
        CatalogLoader.FORGE -> resolveForge(minecraftVersion, loaderVersion)
        CatalogLoader.NEOFORGE -> resolveNeoForge(minecraftVersion, loaderVersion)
        CatalogLoader.FABRIC -> resolveFabric(minecraftVersion, loaderVersion)
        CatalogLoader.QUILT -> resolveQuilt(minecraftVersion, loaderVersion)
        CatalogLoader.VANILLA -> throw CatalogException("原版版本不需要加载器安装器")
    }

    private suspend fun searchVanilla(text: String): List<CatalogEntry> {
        val (root, origin) = loadVersionManifest()
        return root.arrayOrNull("versions").orEmpty()
            .mapNotNull { it as? JsonObject }
            .mapNotNull { item ->
                val id = item.stringOrNull("id") ?: return@mapNotNull null
                CatalogEntry(
                    id = id,
                    kind = CatalogEntryKind.GAME_VERSION,
                    origin = origin,
                    title = id,
                    subtitle = when (item.stringOrNull("type")) {
                        "release" -> "正式版"
                        "snapshot" -> "快照"
                        "old_beta" -> "旧测试版"
                        "old_alpha" -> "旧早期版"
                        else -> "Minecraft 版本"
                    },
                    versionLabel = item.stringOrNull("releaseTime"),
                    gameVersions = listOf(id),
                    loaders = listOf(CatalogLoader.VANILLA),
                    updatedAt = item.stringOrNull("releaseTime"),
                )
            }
            .filter { entry -> text.isBlank() || entry.title.contains(text.trim(), ignoreCase = true) }
            .take(MAX_RESULTS)
    }

    private suspend fun loadVersionManifest(): Pair<JsonObject, CatalogOrigin> {
        return try {
            http.getObject("${endpoints.bmclapi.trimEnd('/')}/mc/game/version_manifest_v2.json") to
                CatalogOrigin.BMCLAPI
        } catch (cause: kotlinx.coroutines.CancellationException) {
            throw cause
        } catch (_: Exception) {
            http.getObject(endpoints.mojangManifest) to CatalogOrigin.MOJANG
        }
    }

    private suspend fun searchForge(minecraftVersion: String, text: String): List<CatalogEntry> {
        val root = http.getJson("${endpoints.bmclapi.trimEnd('/')}/forge/minecraft/${encode(minecraftVersion)}")
        return (root as? JsonArray).orEmpty().mapNotNull { element ->
            val item = element as? JsonObject ?: return@mapNotNull null
            val version = item.stringOrNull("version") ?: return@mapNotNull null
            loaderEntry(CatalogLoader.FORGE, CatalogOrigin.BMCLAPI, minecraftVersion, version)
        }.filterByText(text)
    }

    private suspend fun searchNeoForge(minecraftVersion: String, text: String): List<CatalogEntry> {
        val root = http.getJson("${endpoints.bmclapi.trimEnd('/')}/neoforge/list/${encode(minecraftVersion)}")
        return (root as? JsonArray).orEmpty().mapNotNull { element ->
            val item = element as? JsonObject ?: return@mapNotNull null
            val version = item.stringOrNull("version") ?: return@mapNotNull null
            loaderEntry(CatalogLoader.NEOFORGE, CatalogOrigin.BMCLAPI, minecraftVersion, version)
        }.filterByText(text)
    }

    private suspend fun searchFabric(minecraftVersion: String, text: String): List<CatalogEntry> {
        val root = http.getJson(
            "${endpoints.fabricMeta.trimEnd('/')}/versions/loader/${encode(minecraftVersion)}",
        )
        return (root as? JsonArray).orEmpty().mapNotNull { element ->
            val item = element as? JsonObject ?: return@mapNotNull null
            val version = item.objectOrNull("loader")?.stringOrNull("version") ?: return@mapNotNull null
            loaderEntry(CatalogLoader.FABRIC, CatalogOrigin.FABRIC, minecraftVersion, version)
        }.filterByText(text)
    }

    private suspend fun searchQuilt(minecraftVersion: String, text: String): List<CatalogEntry> {
        val root = http.getJson(
            "${endpoints.quiltMeta.trimEnd('/')}/versions/loader/${encode(minecraftVersion)}",
        )
        return (root as? JsonArray).orEmpty().mapNotNull { element ->
            val item = element as? JsonObject ?: return@mapNotNull null
            val version = item.objectOrNull("loader")?.stringOrNull("version") ?: return@mapNotNull null
            loaderEntry(CatalogLoader.QUILT, CatalogOrigin.QUILT, minecraftVersion, version)
        }.filterByText(text)
    }

    private fun loaderEntry(
        loader: CatalogLoader,
        origin: CatalogOrigin,
        minecraftVersion: String,
        version: String,
    ) = CatalogEntry(
        id = "${loader.name.lowercase()}:$minecraftVersion:$version",
        kind = CatalogEntryKind.LOADER,
        origin = origin,
        title = "${loader.displayName()} $version",
        subtitle = "Minecraft $minecraftVersion",
        versionLabel = version,
        gameVersions = listOf(minecraftVersion),
        loaders = listOf(loader),
    )

    private suspend fun resolveForge(minecraftVersion: String, loaderVersion: String): LoaderArtifact {
        val coordinate = "$minecraftVersion-$loaderVersion"
        val url = "https://maven.minecraftforge.net/net/minecraftforge/forge/$coordinate/forge-$coordinate-installer.jar"
        return LoaderArtifact(
            loader = CatalogLoader.FORGE,
            minecraftVersion = minecraftVersion,
            loaderVersion = loaderVersion,
            installer = installerFile("forge-$coordinate-installer.jar", listOf(url), "Forge $loaderVersion"),
        )
    }

    private suspend fun resolveNeoForge(minecraftVersion: String, loaderVersion: String): LoaderArtifact {
        val (coordinate, artifact) = if (minecraftVersion == "1.20.1") {
            "$minecraftVersion-$loaderVersion" to "forge"
        } else {
            loaderVersion to "neoforge"
        }
        val path = if (artifact == "forge") {
            "net/neoforged/forge/$coordinate/forge-$coordinate-installer.jar"
        } else {
            "net/neoforged/neoforge/$coordinate/neoforge-$coordinate-installer.jar"
        }
        return LoaderArtifact(
            loader = CatalogLoader.NEOFORGE,
            minecraftVersion = minecraftVersion,
            loaderVersion = loaderVersion,
            installer = installerFile(
                "$artifact-$coordinate-installer.jar",
                listOf("https://maven.neoforged.net/releases/$path"),
                "NeoForge $loaderVersion",
            ),
        )
    }

    private suspend fun resolveFabric(minecraftVersion: String, loaderVersion: String): LoaderArtifact {
        val installer = http.getJson("${endpoints.fabricMeta.trimEnd('/')}/versions/installer")
            .let { it as? JsonArray }
            ?.firstOrNull() as? JsonObject
            ?: throw CatalogException("Fabric 安装器版本接口返回格式无效")
        val version = installer.requiredString("version", "Fabric 安装器")
        val url = "${endpoints.fabricMaven.trimEnd('/')}/net/fabricmc/fabric-installer/$version/fabric-installer-$version.jar"
        return LoaderArtifact(
            loader = CatalogLoader.FABRIC,
            minecraftVersion = minecraftVersion,
            loaderVersion = loaderVersion,
            installer = installerFile("fabric-installer-$version.jar", listOf(url), "Fabric $loaderVersion"),
        )
    }

    private suspend fun resolveQuilt(minecraftVersion: String, loaderVersion: String): LoaderArtifact {
        val installer = http.getJson("${endpoints.quiltMeta.trimEnd('/')}/versions/installer")
            .let { it as? JsonArray }
            ?.firstOrNull() as? JsonObject
            ?: throw CatalogException("Quilt 安装器版本接口返回格式无效")
        val version = installer.requiredString("version", "Quilt 安装器")
        val url = installer.requiredString("url", "Quilt 安装器")
        val sha1 = installer.objectOrNull("hashes")?.stringOrNull("sha1")
        return LoaderArtifact(
            loader = CatalogLoader.QUILT,
            minecraftVersion = minecraftVersion,
            loaderVersion = loaderVersion,
            installer = CatalogFile(
                fileName = "quilt-installer-$version.jar",
                sources = listOf(url),
                size = installer.longOrNull("file_size"),
                sha1 = sha1,
                label = "Quilt $loaderVersion",
            ),
        )
    }

    private fun installerFile(name: String, sources: List<String>, label: String): CatalogFile = CatalogFile(
        fileName = name,
        sources = sources,
        size = null,
        label = label,
    )

    private fun List<CatalogEntry>.filterByText(text: String): List<CatalogEntry> =
        filter { entry -> text.isBlank() || entry.title.contains(text.trim(), ignoreCase = true) }
            .take(MAX_RESULTS)

    private fun CatalogLoader.displayName(): String = when (this) {
        CatalogLoader.VANILLA -> "原版"
        CatalogLoader.FORGE -> "Forge"
        CatalogLoader.NEOFORGE -> "NeoForge"
        CatalogLoader.FABRIC -> "Fabric"
        CatalogLoader.QUILT -> "Quilt"
    }

    private fun encode(value: String): String = URLEncoder.encode(value, StandardCharsets.UTF_8)

    private companion object {
        const val MAX_RESULTS = 60
    }
}
