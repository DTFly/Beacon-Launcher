package dev.beacon.launcher.infrastructure.catalog

import dev.beacon.launcher.core.model.catalog.CatalogCategory
import dev.beacon.launcher.core.model.catalog.CatalogDownloadPhase
import dev.beacon.launcher.core.model.catalog.CatalogDownloadProgress
import dev.beacon.launcher.core.model.catalog.CatalogDownloadResult
import dev.beacon.launcher.core.model.catalog.CatalogEntry
import dev.beacon.launcher.core.model.catalog.CatalogException
import dev.beacon.launcher.core.model.catalog.CatalogInstallTarget
import dev.beacon.launcher.infrastructure.download.DigestAlgorithm
import dev.beacon.launcher.infrastructure.download.DownloadRequest
import dev.beacon.launcher.infrastructure.download.FileDigest
import dev.beacon.launcher.infrastructure.download.FileDownloadEngine
import dev.beacon.launcher.library.common.path.PathStandards
import java.io.IOException
import java.nio.file.Files
import java.nio.file.Path
import java.util.zip.ZipFile
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

internal class CatalogContentInstaller(
    private val downloadEngine: FileDownloadEngine,
    private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun download(
        category: CatalogCategory,
        entry: CatalogEntry,
        file: CatalogFile,
        target: CatalogInstallTarget,
        onProgress: (CatalogDownloadProgress) -> Unit,
    ): CatalogDownloadResult {
        val minecraftDirectory = PathStandards.normalize(Path.of(target.minecraftDirectory))
        val destinationDirectory = destinationDirectory(category, minecraftDirectory, target)
        withContext(ioDispatcher) { Files.createDirectories(destinationDirectory) }
        val destination = destinationDirectory.resolve(file.fileName)
        val digests = buildList {
            file.sha1?.takeIf { it.length == 40 }?.let { add(FileDigest(DigestAlgorithm.SHA1, it)) }
            file.sha256?.takeIf { it.length == 64 }?.let { add(FileDigest(DigestAlgorithm.SHA256, it)) }
        }
        onProgress(CatalogDownloadProgress(CatalogDownloadPhase.PREPARING, currentItem = file.label))
        val summary = downloadEngine.downloadCatalog(
            requests = listOf(
                DownloadRequest(
                    destination = destination,
                    sources = file.sources,
                    size = file.size,
                    digests = digests,
                    label = file.label,
                    verifyExistingDigest = digests.isNotEmpty(),
                ),
            ),
            onProgress = onProgress,
        )
        val finalDestination = if (category == CatalogCategory.MAP &&
            file.fileName.endsWith(".zip", ignoreCase = true)
        ) {
            extractMap(destination, destinationDirectory, entry.title, onProgress)
        } else {
            destination
        }
        onProgress(CatalogDownloadProgress(CatalogDownloadPhase.COMPLETED, currentItem = entry.title))
        return CatalogDownloadResult(
            title = entry.title,
            destination = finalDestination.toString(),
            downloadedFiles = summary.downloadedFiles,
        )
    }

    private fun destinationDirectory(
        category: CatalogCategory,
        minecraftDirectory: Path,
        target: CatalogInstallTarget,
    ): Path {
        if (target.instanceFolderName.isBlank()) {
            throw CatalogException("先选择一个实例，再下载${category.displayName()}")
        }
        val versionDirectory = minecraftDirectory.resolve("versions").resolve(target.instanceFolderName)
        val gameDirectory = if (target.versionIsolationEnabled) versionDirectory else minecraftDirectory
        return when (category) {
            CatalogCategory.MOD -> gameDirectory.resolve("mods")
            CatalogCategory.MODPACK -> gameDirectory.resolve("modpacks")
            CatalogCategory.RESOURCE_PACK -> gameDirectory.resolve("resourcepacks")
            CatalogCategory.SHADER_PACK -> gameDirectory.resolve("shaderpacks")
            CatalogCategory.DATA_PACK -> gameDirectory.resolve("datapacks")
            CatalogCategory.MAP -> minecraftDirectory.resolve("downloads/maps")
            CatalogCategory.VANILLA -> error("原版不通过内容下载器处理")
        }
    }

    private suspend fun extractMap(
        archive: Path,
        downloadsDirectory: Path,
        title: String,
        onProgress: (CatalogDownloadProgress) -> Unit,
    ): Path = withContext(ioDispatcher) {
        val folder = safeCatalogFileName(title, "Minecraft Map").ifBlank { "Minecraft Map" }
        val destination = downloadsDirectory.resolve(folder)
        Files.createDirectories(destination)
        onProgress(CatalogDownloadProgress(CatalogDownloadPhase.EXTRACTING, currentItem = title))
        try {
            ZipFile(archive.toFile()).use { zip ->
                val entries = zip.entries().asSequence().toList()
                if (entries.size > MAX_ARCHIVE_ENTRIES) {
                    throw CatalogException("地图压缩包文件数量过多")
                }
                val worldPrefix = entries.asSequence()
                    .map { it.name.replace('\\', '/') }
                    .firstOrNull { it.endsWith("/level.dat", ignoreCase = true) }
                    ?.removeSuffix("level.dat")
                    .orEmpty()
                var extractedBytes = 0L
                for (entry in entries) {
                    val relative = entry.name.replace('\\', '/').removePrefix(worldPrefix)
                    if (relative.isBlank()) continue
                    val output = destination.resolve(relative).normalize()
                    if (!output.startsWith(destination)) {
                        throw CatalogException("地图压缩包包含无效路径")
                    }
                    if (entry.isDirectory) {
                        Files.createDirectories(output)
                        continue
                    }
                    Files.createDirectories(output.parent)
                    zip.getInputStream(entry).use { input ->
                        Files.newOutputStream(output).use { stream ->
                            val buffer = ByteArray(DEFAULT_BUFFER_SIZE)
                            while (true) {
                                val count = input.read(buffer)
                                if (count < 0) break
                                extractedBytes += count
                                if (extractedBytes > MAX_ARCHIVE_BYTES) {
                                    throw CatalogException("地图解压后体积过大")
                                }
                                stream.write(buffer, 0, count)
                            }
                        }
                    }
                }
            }
        } catch (cause: CatalogException) {
            throw cause
        } catch (cause: IOException) {
            throw CatalogException("无法解压地图：${cause.message ?: "压缩包损坏"}", cause)
        }
        destination
    }

    private fun CatalogCategory.displayName(): String = when (this) {
        CatalogCategory.VANILLA -> "原版"
        CatalogCategory.MOD -> "模组"
        CatalogCategory.MODPACK -> "整合包"
        CatalogCategory.RESOURCE_PACK -> "资源包"
        CatalogCategory.SHADER_PACK -> "光影包"
        CatalogCategory.DATA_PACK -> "数据包"
        CatalogCategory.MAP -> "地图"
    }

    private companion object {
        const val MAX_ARCHIVE_ENTRIES = 100_000
        const val MAX_ARCHIVE_BYTES = 5L * 1024 * 1024 * 1024
    }
}
