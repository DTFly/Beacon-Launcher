package dev.beacon.launcher.infrastructure.catalog

import dev.beacon.launcher.core.model.account.AccountId
import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.account.AccountType
import dev.beacon.launcher.core.model.catalog.CatalogDownloadPhase
import dev.beacon.launcher.core.model.catalog.CatalogDownloadProgress
import dev.beacon.launcher.core.model.catalog.CatalogDownloadResult
import dev.beacon.launcher.core.model.catalog.CatalogException
import dev.beacon.launcher.core.model.catalog.CatalogInstallTarget
import dev.beacon.launcher.core.model.config.VersionIsolationMode
import dev.beacon.launcher.core.model.launch.GameLaunchOptions
import dev.beacon.launcher.core.model.launch.GameLaunchRequest
import dev.beacon.launcher.core.model.version.VersionId
import dev.beacon.launcher.infrastructure.download.DigestAlgorithm
import dev.beacon.launcher.infrastructure.download.DownloadRequest
import dev.beacon.launcher.infrastructure.download.FileDigest
import dev.beacon.launcher.infrastructure.download.FileDownloadEngine
import dev.beacon.launcher.infrastructure.launch.MinecraftFileCompleter
import dev.beacon.launcher.infrastructure.launch.minecraftDownloadSources
import dev.beacon.launcher.library.common.path.PathStandards
import java.nio.file.Files
import java.nio.file.Path
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.coroutines.withContext
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

internal class MinecraftInstaller(
    private val downloadEngine: FileDownloadEngine,
    private val minecraftCatalog: MinecraftCatalogClient,
    private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    private val fileCompleter = MinecraftFileCompleter(downloadEngine)

    suspend fun installVersion(
        versionId: String,
        target: CatalogInstallTarget,
        onProgress: (CatalogDownloadProgress) -> Unit,
    ): CatalogDownloadResult {
        requireSafeSegment(versionId, "Minecraft 版本")
        onProgress(CatalogDownloadProgress(CatalogDownloadPhase.PREPARING, currentItem = "读取 Minecraft $versionId"))
        val artifact = minecraftCatalog.resolveVersion(versionId)
        val minecraftDirectory = PathStandards.normalize(Path.of(target.minecraftDirectory))
        val versionDirectory = minecraftDirectory.resolve("versions").resolve(versionId)
        val versionJson = versionDirectory.resolve("$versionId.json")
        withContext(ioDispatcher) { Files.createDirectories(versionDirectory) }
        val versionDownload = downloadEngine.downloadCatalog(
            requests = listOf(
                DownloadRequest(
                    destination = versionJson,
                    sources = minecraftDownloadSources(artifact.url),
                    digests = listOf(FileDigest(DigestAlgorithm.SHA1, artifact.sha1)),
                    label = "Minecraft $versionId 版本信息",
                    verifyExistingDigest = true,
                    allowParallelRanges = false,
                ),
            ),
            onProgress = onProgress,
        )
        val request = GameLaunchRequest(
            versionId = VersionId(versionId),
            versionFolderName = versionId,
            account = CATALOG_ACCOUNT,
            minecraftDirectory = target.minecraftDirectory,
            dataDirectory = target.dataDirectory,
            options = GameLaunchOptions(
                memoryMegabytes = 1024,
                versionIsolation = VersionIsolationMode.ENABLED,
            ),
        )
        fileCompleter.complete(request) { progress ->
            onProgress(
                CatalogDownloadProgress(
                    phase = CatalogDownloadPhase.DOWNLOADING,
                    currentItem = progress.currentItem,
                    completedFiles = progress.completedFiles,
                    totalFiles = progress.totalFiles,
                ),
            )
        }
        onProgress(CatalogDownloadProgress(CatalogDownloadPhase.COMPLETED, currentItem = versionId))
        return CatalogDownloadResult(
            title = "Minecraft $versionId",
            destination = versionDirectory.toString(),
            downloadedFiles = versionDownload.downloadedFiles,
        )
    }

    suspend fun installLoader(
        loader: dev.beacon.launcher.core.model.catalog.CatalogLoader,
        minecraftVersion: String,
        loaderVersion: String,
        target: CatalogInstallTarget,
        onProgress: (CatalogDownloadProgress) -> Unit,
    ): CatalogDownloadResult {
        requireSafeSegment(minecraftVersion, "Minecraft 版本")
        val minecraftDirectory = PathStandards.normalize(Path.of(target.minecraftDirectory))
        val vanillaJson = minecraftDirectory.resolve("versions/$minecraftVersion/$minecraftVersion.json")
        if (!Files.isRegularFile(vanillaJson)) {
            installVersion(minecraftVersion, target, onProgress)
        }
        onProgress(CatalogDownloadProgress(CatalogDownloadPhase.PREPARING, currentItem = "准备 $loaderVersion 安装器"))
        val artifact = minecraftCatalog.resolveLoader(loader, minecraftVersion, loaderVersion)
        val cacheDirectory = PathStandards.normalize(Path.of(target.dataDirectory))
            .resolve("cache/catalog/loaders")
        withContext(ioDispatcher) { Files.createDirectories(cacheDirectory) }
        val installerFile = cacheDirectory.resolve(artifact.installer.fileName)
        val digest = when {
            artifact.installer.sha1 != null -> listOf(FileDigest(DigestAlgorithm.SHA1, artifact.installer.sha1))
            artifact.installer.sha256 != null -> listOf(FileDigest(DigestAlgorithm.SHA256, artifact.installer.sha256))
            else -> emptyList()
        }
        val installerSummary = downloadEngine.downloadCatalog(
            requests = listOf(
                DownloadRequest(
                    destination = installerFile,
                    sources = artifact.installer.sources.flatMap(::minecraftDownloadSources).distinct(),
                    size = artifact.installer.size,
                    digests = digest,
                    label = artifact.installer.label,
                ),
            ),
            onProgress = onProgress,
        )
        runInstaller(
            artifact = artifact,
            installerFile = installerFile,
            minecraftDirectory = minecraftDirectory,
            onProgress = onProgress,
        )
        onProgress(CatalogDownloadProgress(CatalogDownloadPhase.COMPLETED, currentItem = "${loader.name} $loaderVersion"))
        return CatalogDownloadResult(
            title = "${loader.name} $loaderVersion",
            destination = minecraftDirectory.resolve("versions").toString(),
            downloadedFiles = installerSummary.downloadedFiles,
        )
    }

    private suspend fun runInstaller(
        artifact: LoaderArtifact,
        installerFile: Path,
        minecraftDirectory: Path,
        onProgress: (CatalogDownloadProgress) -> Unit,
    ) {
        val command = mutableListOf(
            javaExecutable().toString(),
            "-jar",
            installerFile.toString(),
        )
        when (artifact.loader) {
            dev.beacon.launcher.core.model.catalog.CatalogLoader.FORGE,
            dev.beacon.launcher.core.model.catalog.CatalogLoader.NEOFORGE,
            -> command += listOf("--installClient", minecraftDirectory.toString())

            dev.beacon.launcher.core.model.catalog.CatalogLoader.FABRIC -> command += listOf(
                "client",
                "-dir",
                minecraftDirectory.toString(),
                "-mcversion",
                artifact.minecraftVersion,
                "-loader",
                artifact.loaderVersion,
                "-noprofile",
            )

            dev.beacon.launcher.core.model.catalog.CatalogLoader.QUILT -> command += listOf(
                "install",
                "client",
                artifact.minecraftVersion,
                artifact.loaderVersion,
                "--install-dir=${minecraftDirectory}",
                "--no-profile",
            )

            dev.beacon.launcher.core.model.catalog.CatalogLoader.VANILLA ->
                throw CatalogException("原版版本不需要加载器安装器")
        }
        onProgress(CatalogDownloadProgress(CatalogDownloadPhase.EXTRACTING, currentItem = artifact.installer.label))
        val process = withContext(ioDispatcher) {
            try {
                ProcessBuilder(command)
                    .redirectOutput(ProcessBuilder.Redirect.DISCARD)
                    .redirectError(ProcessBuilder.Redirect.DISCARD)
                    .start()
            } catch (cause: Exception) {
                throw CatalogException("无法运行 ${artifact.installer.label} 安装器", cause)
            }
        }
        val exitCode = try {
            withTimeoutOrNull(LOADER_INSTALL_TIMEOUT_MILLIS) {
                suspendCancellableCoroutine<Int> { continuation ->
                    process.onExit().whenComplete { finished, failure ->
                        if (!continuation.isActive) return@whenComplete
                        if (failure != null) {
                            continuation.resumeWithException(failure)
                        } else {
                            continuation.resume(finished.exitValue())
                        }
                    }
                    continuation.invokeOnCancellation {
                        process.destroy()
                        if (process.isAlive) process.destroyForcibly()
                    }
                }
            } ?: throw CatalogException("${artifact.installer.label} 安装超时")
        } finally {
            if (process.isAlive) {
                process.destroy()
                process.destroyForcibly()
            }
        }
        if (exitCode != 0) {
            throw CatalogException("${artifact.installer.label} 安装失败（退出码 $exitCode）")
        }
    }

    private fun javaExecutable(): Path {
        val executable = if (System.getProperty("os.name").startsWith("Windows", ignoreCase = true)) {
            "java.exe"
        } else {
            "java"
        }
        return Path.of(System.getProperty("java.home"), "bin", executable)
    }

    private fun requireSafeSegment(value: String, label: String) {
        if (value.isBlank() || Path.of(value).nameCount != 1 || value in setOf(".", "..")) {
            throw CatalogException("$label 名称无效：$value")
        }
    }

    private companion object {
        const val LOADER_INSTALL_TIMEOUT_MILLIS = 20 * 60 * 1000L
        val CATALOG_ACCOUNT = AccountSummary(
            id = AccountId("beacon-catalog-installer"),
            displayName = "Beacon Launcher",
            type = AccountType.OFFLINE,
        )
    }
}
