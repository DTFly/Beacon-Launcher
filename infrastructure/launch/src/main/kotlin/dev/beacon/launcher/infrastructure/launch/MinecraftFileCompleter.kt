package dev.beacon.launcher.infrastructure.launch

import dev.beacon.launcher.core.domain.launch.GameFileCompleter
import dev.beacon.launcher.core.domain.launch.GameLaunchException
import dev.beacon.launcher.core.model.launch.FileCompletionPhase
import dev.beacon.launcher.core.model.launch.FileCompletionProgress
import dev.beacon.launcher.core.model.launch.GameLaunchRequest
import dev.beacon.launcher.infrastructure.download.DigestAlgorithm
import dev.beacon.launcher.infrastructure.download.DownloadCancellation
import dev.beacon.launcher.infrastructure.download.DownloadCancelledException
import dev.beacon.launcher.infrastructure.download.DownloadEngineOptions
import dev.beacon.launcher.infrastructure.download.DownloadException
import dev.beacon.launcher.infrastructure.download.DownloadProgress
import dev.beacon.launcher.infrastructure.download.DownloadRequest
import dev.beacon.launcher.infrastructure.download.FileDigest
import dev.beacon.launcher.infrastructure.download.FileDownloadEngine
import dev.beacon.launcher.library.common.path.PathStandards
import java.nio.file.Files
import java.nio.file.Path
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject

class MinecraftFileCompleter internal constructor(
    private val environment: LaunchEnvironment,
    private val downloader: FileDownloadEngine,
    private val ioDispatcher: CoroutineDispatcher,
    private val resourceBaseUrl: String,
) : GameFileCompleter {
    constructor(downloadEngine: FileDownloadEngine) : this(
        environment = LaunchEnvironment.current(),
        downloader = downloadEngine,
        ioDispatcher = Dispatchers.IO,
        resourceBaseUrl = DEFAULT_RESOURCE_BASE_URL,
    )

    constructor() : this(
        downloadEngine = FileDownloadEngine(DownloadEngineOptions()),
    )

    override suspend fun complete(
        request: GameLaunchRequest,
        onProgress: (FileCompletionProgress) -> Unit,
    ) = withContext(ioDispatcher) {
        onProgress(FileCompletionProgress(FileCompletionPhase.CHECKING, currentItem = "检查版本文件"))
        val folderName = request.versionFolderName
        if (folderName.isBlank() || Path.of(folderName).nameCount != 1 || folderName in setOf(".", "..")) {
            throw GameLaunchException("版本文件夹名称无效：$folderName")
        }

        val minecraftDirectory = PathStandards.normalize(Path.of(request.minecraftDirectory))
        val versionDirectory = PathStandards.normalize(minecraftDirectory.resolve("versions").resolve(folderName))
        if (!Files.isDirectory(versionDirectory)) {
            throw GameLaunchException("未找到版本文件夹：$versionDirectory")
        }
        val manifest = MinecraftVersionManifestLoader(minecraftDirectory).load(folderName)
        val librariesDirectory = PathStandards.normalize(minecraftDirectory.resolve("libraries"))
        val assetsDirectory = PathStandards.normalize(minecraftDirectory.resolve("assets"))
        val features = mapOf("is_quick_play_multiplayer" to !request.options.autoJoinServer.isNullOrBlank())
        val libraries = LibraryResolver(environment, features).resolve(manifest.libraries, librariesDirectory)

        val assetIndexFile = assetsDirectory.resolve("indexes").resolve("${manifest.assetIndexId}.json")
        val indexRequest = manifest.assetIndexDownload?.let { artifact ->
            DownloadRequest(
                destination = assetIndexFile,
                sources = minecraftDownloadSources(artifact.url),
                size = artifact.size,
                digests = artifact.sha1?.takeIf(String::isNotBlank)
                    ?.let { listOf(FileDigest(DigestAlgorithm.SHA1, it)) }
                    .orEmpty(),
                label = "资源索引 ${manifest.assetIndexId}",
                verifyExistingDigest = true,
                allowParallelRanges = false,
            )
        }
        if (indexRequest == null && !Files.isRegularFile(assetIndexFile)) {
            throw GameLaunchException("缺少资源索引且版本 JSON 没有下载地址：${manifest.assetIndexId}")
        }
        if (indexRequest != null) {
            downloadRequests(listOf(indexRequest), onProgress)
        }
        if (!Files.isRegularFile(assetIndexFile)) {
            throw GameLaunchException("缺少资源索引：$assetIndexFile")
        }

        val requests = linkedMapOf<Path, DownloadRequest>()
        fun addRequest(downloadRequest: DownloadRequest) {
            requests.putIfAbsent(PathStandards.normalize(downloadRequest.destination), downloadRequest)
        }

        for (library in libraries.files) {
            val url = library.url
            if (url == null) {
                if (library.required && !isLocalLibraryPresent(library.path, library.size)) {
                    throw GameLaunchException("缺少游戏库且没有下载地址：${library.path}")
                }
                continue
            }
            addRequest(
                DownloadRequest(
                    destination = library.path,
                    sources = minecraftDownloadSources(url),
                    size = library.size,
                    digests = library.sha1?.takeIf(String::isNotBlank)
                        ?.let { listOf(FileDigest(DigestAlgorithm.SHA1, it)) }
                        .orEmpty(),
                    label = "libraries/${library.path.fileName}",
                ),
            )
        }

        if (!hasAnyVersionJar(manifest.versionFolders)) {
            val client = manifest.clientDownload
                ?: throw GameLaunchException("缺少客户端 jar 且版本 JSON 没有下载地址")
            val jarFolder = manifest.clientJarFolder ?: versionDirectory
            val jarName = "${manifest.jarId ?: jarFolder.fileName}.jar"
            addRequest(
                DownloadRequest(
                    destination = jarFolder.resolve(jarName),
                    sources = minecraftDownloadSources(client.url),
                    size = client.size,
                    digests = client.sha1?.takeIf(String::isNotBlank)
                        ?.let { listOf(FileDigest(DigestAlgorithm.SHA1, it)) }
                        .orEmpty(),
                    label = "客户端 $jarName",
                ),
            )
        }

        val loggingFileId = manifest.loggingFileId
        val loggingDownload = manifest.loggingDownload
        if (loggingFileId != null && loggingDownload != null) {
            addRequest(
                DownloadRequest(
                    destination = assetsDirectory.resolve("log_configs").resolve(loggingFileId),
                    sources = minecraftDownloadSources(loggingDownload.url),
                    size = loggingDownload.size,
                    digests = loggingDownload.sha1?.takeIf(String::isNotBlank)
                        ?.let { listOf(FileDigest(DigestAlgorithm.SHA1, it)) }
                        .orEmpty(),
                    label = "日志配置 $loggingFileId",
                ),
            )
        }

        for (assetRequest in collectAssetRequests(assetIndexFile, assetsDirectory)) {
            addRequest(assetRequest)
        }

        var lastProgress = FileCompletionProgress(
            phase = FileCompletionPhase.DOWNLOADING,
            completedFiles = 0,
            totalFiles = requests.size,
            currentItem = requests.values.firstOrNull()?.label,
        )
        downloadRequests(requests.values.toList(), onProgress) { progress ->
            lastProgress = progress
            onProgress(progress)
        }
        onProgress(
            FileCompletionProgress(
                phase = FileCompletionPhase.READY,
                completedFiles = lastProgress.completedFiles,
                totalFiles = lastProgress.totalFiles,
                currentItem = "文件已就绪",
            ),
        )
    }

    private suspend fun downloadRequests(
        requests: List<DownloadRequest>,
        onProgress: (FileCompletionProgress) -> Unit,
        onMappedProgress: (FileCompletionProgress) -> Unit = onProgress,
    ) {
        if (requests.isEmpty()) return
        val cancellation = DownloadCancellation()
        val completion = currentCoroutineContext()[Job]?.invokeOnCompletion {
            cancellation.cancel()
        }
        try {
            downloader.downloadAll(
                requests = requests,
                onProgress = { progress ->
                    onMappedProgress(progress.toLaunchProgress())
                },
                cancellation = cancellation,
            )
        } catch (cause: DownloadCancelledException) {
            throw CancellationException("文件补全已取消", cause)
        } catch (cause: DownloadException) {
            throw GameLaunchException("无法补全游戏文件：${cause.message ?: "下载失败"}", cause)
        } finally {
            completion?.dispose()
        }
    }

    private fun DownloadProgress.toLaunchProgress(): FileCompletionProgress =
        FileCompletionProgress(
            phase = FileCompletionPhase.DOWNLOADING,
            completedFiles = completedFiles,
            totalFiles = totalFiles,
            currentItem = currentItem,
        )

    private fun collectAssetRequests(
        assetIndexFile: Path,
        assetsDirectory: Path,
    ): List<DownloadRequest> {
        val root = try {
            JSON.parseToJsonElement(Files.readString(assetIndexFile).removePrefix("\uFEFF")) as? JsonObject
        } catch (cause: Exception) {
            throw GameLaunchException("资源索引格式无效：$assetIndexFile", cause)
        } ?: throw GameLaunchException("资源索引格式无效：$assetIndexFile")
        val objects = root.objectOrNull("objects") ?: return emptyList()
        val requests = linkedMapOf<Path, DownloadRequest>()
        for ((assetName, element) in objects) {
            val asset = element as? JsonObject ?: continue
            val hash = asset.stringOrNull("hash") ?: continue
            if (hash.length != 40) throw GameLaunchException("资源 $assetName 的哈希无效")
            val prefix = hash.substring(0, 2)
            val destination = PathStandards.normalize(
                assetsDirectory.resolve("objects").resolve(prefix).resolve(hash),
            )
            val sourceUrl = "$resourceBaseUrl/$prefix/$hash"
            requests.putIfAbsent(
                destination,
                DownloadRequest(
                    destination = destination,
                    sources = minecraftDownloadSources(sourceUrl),
                    size = asset.longOrNull("size"),
                    digests = listOf(FileDigest(DigestAlgorithm.SHA1, hash)),
                    label = "assets/$assetName",
                ),
            )
        }
        return requests.values.toList()
    }

    private fun isLocalLibraryPresent(file: Path, expectedSize: Long?): Boolean =
        Files.isRegularFile(file) && (expectedSize == null || Files.size(file) == expectedSize)

    private fun hasAnyVersionJar(versionFolders: List<Path>): Boolean =
        versionFolders.any { folder ->
            if (!Files.isDirectory(folder)) return@any false
            Files.newDirectoryStream(folder, "*.jar").use { jars ->
                jars.any { jar -> Files.isRegularFile(jar) && Files.size(jar) > 0L }
            }
        }

    private companion object {
        const val DEFAULT_RESOURCE_BASE_URL = "https://resources.download.minecraft.net"
        val JSON = Json { ignoreUnknownKeys = true }
    }
}
