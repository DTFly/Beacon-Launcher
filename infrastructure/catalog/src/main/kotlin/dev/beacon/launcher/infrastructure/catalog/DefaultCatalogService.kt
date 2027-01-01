package dev.beacon.launcher.infrastructure.catalog

import dev.beacon.launcher.core.domain.catalog.CatalogService
import dev.beacon.launcher.core.model.catalog.CatalogCategory
import dev.beacon.launcher.core.model.catalog.CatalogDownloadProgress
import dev.beacon.launcher.core.model.catalog.CatalogDownloadResult
import dev.beacon.launcher.core.model.catalog.CatalogEntry
import dev.beacon.launcher.core.model.catalog.CatalogEntryKind
import dev.beacon.launcher.core.model.catalog.CatalogException
import dev.beacon.launcher.core.model.catalog.CatalogInstallTarget
import dev.beacon.launcher.core.model.catalog.CatalogLoader
import dev.beacon.launcher.core.model.catalog.CatalogOrigin
import dev.beacon.launcher.core.model.catalog.CatalogQuery
import dev.beacon.launcher.core.model.catalog.CatalogSearchResult
import dev.beacon.launcher.core.model.catalog.CatalogSource
import dev.beacon.launcher.infrastructure.download.FileDownloadEngine
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope

class DefaultCatalogService(
    downloadEngine: FileDownloadEngine,
    curseForgeApiKey: String,
    private val endpoints: CatalogEndpoints = CatalogEndpoints(),
) : CatalogService {
    private val http = CatalogHttpClient()
    private val minecraftCatalog = MinecraftCatalogClient(http, endpoints)
    private val modrinth = ModrinthCatalogClient(http, endpoints)
    private val curseForge = CurseForgeCatalogClient(http, endpoints, curseForgeApiKey)
    private val minecraftInstaller = MinecraftInstaller(downloadEngine, minecraftCatalog)
    private val contentInstaller = CatalogContentInstaller(downloadEngine)

    override suspend fun search(query: CatalogQuery): CatalogSearchResult {
        if (query.category == CatalogCategory.VANILLA) {
            return minecraftCatalog.search(query)
        }
        val entries = when (query.source) {
            CatalogSource.AUTO -> searchAuto(query)
            CatalogSource.MODRINTH -> searchWithMirrorFallback(query, modrinth = true)
            CatalogSource.CURSEFORGE -> curseForge.search(query, mirror = false)
            CatalogSource.MCIM -> searchMcim(query)
        }
        return CatalogSearchResult(deduplicate(entries).take(MAX_RESULTS))
    }

    override suspend fun download(
        entry: CatalogEntry,
        target: CatalogInstallTarget,
        onProgress: (CatalogDownloadProgress) -> Unit,
    ): CatalogDownloadResult {
        val category = entry.kind.toCategory()
        if (category == CatalogCategory.VANILLA) {
            return if (entry.kind == CatalogEntryKind.LOADER) {
                val loader = entry.loaders.firstOrNull()
                    ?: throw CatalogException("加载器条目缺少类型")
                val minecraftVersion = entry.gameVersions.firstOrNull()
                    ?: throw CatalogException("加载器条目缺少 Minecraft 版本")
                val loaderVersion = entry.versionLabel
                    ?: throw CatalogException("加载器条目缺少版本")
                minecraftInstaller.installLoader(
                    loader = loader,
                    minecraftVersion = minecraftVersion,
                    loaderVersion = loaderVersion,
                    target = target,
                    onProgress = onProgress,
                )
            } else {
                minecraftInstaller.installVersion(entry.id, target, onProgress)
            }
        }
        val query = CatalogQuery(
            category = category,
            source = when (entry.origin) {
                CatalogOrigin.MODRINTH -> CatalogSource.MODRINTH
                CatalogOrigin.CURSEFORGE -> CatalogSource.CURSEFORGE
                CatalogOrigin.MCIM_MODRINTH, CatalogOrigin.MCIM_CURSEFORGE -> CatalogSource.MCIM
                else -> CatalogSource.AUTO
            },
            minecraftVersion = target.minecraftVersion,
            loader = preferredLoader(target.loaders),
        )
        val file = when (entry.origin) {
            CatalogOrigin.MODRINTH -> modrinth.resolveFile(entry, query, mirror = false)
            CatalogOrigin.MCIM_MODRINTH -> modrinth.resolveFile(entry, query, mirror = true)
            CatalogOrigin.CURSEFORGE -> curseForge.resolveFile(entry, query, mirror = false)
            CatalogOrigin.MCIM_CURSEFORGE -> curseForge.resolveFile(entry, query, mirror = true)
            CatalogOrigin.BMCLAPI, CatalogOrigin.MOJANG, CatalogOrigin.FABRIC, CatalogOrigin.QUILT ->
                throw CatalogException("该来源条目不是可安装内容")
        }
        return contentInstaller.download(category, entry, file, target, onProgress)
    }

    override fun close() {
        http.close()
    }

    private suspend fun searchAuto(query: CatalogQuery): List<CatalogEntry> = coroutineScope {
        val modrinthDeferred = async { attemptOrNull { searchWithMirrorFallback(query, modrinth = true) } }
        val curseDeferred = async {
            attemptOrNull {
                curseForge.search(query, mirror = false)
            } ?: attemptOrNull {
                curseForge.search(query, mirror = true)
            }
        }
        val fromModrinth = modrinthDeferred.await()
        val fromCurse = curseDeferred.await()
        if (fromModrinth == null && fromCurse == null) {
            throw CatalogException("Modrinth、CurseForge 和 MCIM 当前均不可用")
        }
        fromModrinth.orEmpty() + fromCurse.orEmpty()
    }

    private suspend fun searchMcim(query: CatalogQuery): List<CatalogEntry> = coroutineScope {
        val modrinthDeferred = async {
            if (query.category.modrinthProjectType() == null) {
                null
            } else {
                attemptOrNull { modrinth.search(query, mirror = true) }
            }
        }
        val curseDeferred = async {
            attemptOrNull { curseForge.search(query, mirror = true) }
        }
        val fromModrinth = modrinthDeferred.await()
        val fromCurse = curseDeferred.await()
        if (fromModrinth == null && fromCurse == null) {
            throw CatalogException("MCIM 镜像当前不可用")
        }
        fromModrinth.orEmpty() + fromCurse.orEmpty()
    }

    private suspend fun searchWithMirrorFallback(
        query: CatalogQuery,
        modrinth: Boolean,
    ): List<CatalogEntry> {
        return if (modrinth) {
            attemptOrNull { this.modrinth.search(query, mirror = false) }
                ?: this.modrinth.search(query, mirror = true)
        } else {
            curseForge.search(query, mirror = false)
        }
    }

    private suspend fun attemptOrNull(block: suspend () -> List<CatalogEntry>): List<CatalogEntry>? =
        try {
            block()
        } catch (cause: CancellationException) {
            throw cause
        } catch (_: Exception) {
            null
        }

    private fun deduplicate(entries: List<CatalogEntry>): List<CatalogEntry> {
        val seen = HashSet<String>()
        return entries.filter { entry ->
            val key = "${entry.title.lowercase()}|${entry.author.orEmpty().lowercase()}"
            seen.add(key)
        }
    }

    private fun preferredLoader(loaders: List<CatalogLoader>): CatalogLoader? =
        loaders.firstOrNull { it != CatalogLoader.VANILLA } ?: loaders.firstOrNull()

    private fun CatalogEntryKind.toCategory(): CatalogCategory = when (this) {
        CatalogEntryKind.GAME_VERSION, CatalogEntryKind.LOADER -> CatalogCategory.VANILLA
        CatalogEntryKind.MOD -> CatalogCategory.MOD
        CatalogEntryKind.MODPACK -> CatalogCategory.MODPACK
        CatalogEntryKind.RESOURCE_PACK -> CatalogCategory.RESOURCE_PACK
        CatalogEntryKind.SHADER_PACK -> CatalogCategory.SHADER_PACK
        CatalogEntryKind.DATA_PACK -> CatalogCategory.DATA_PACK
        CatalogEntryKind.MAP -> CatalogCategory.MAP
    }

    private companion object {
        const val MAX_RESULTS = 48
    }
}
