package dev.beacon.launcher.infrastructure.download.bootstrap

import dev.beacon.launcher.infrastructure.download.DownloadEngineOptions
import dev.beacon.launcher.infrastructure.download.DownloadException
import dev.beacon.launcher.infrastructure.download.DownloadRequest
import dev.beacon.launcher.infrastructure.download.FileDownloadEngine
import dev.beacon.launcher.infrastructure.download.FileIntegrityVerifier
import java.nio.file.Files
import java.nio.file.Path
import kotlin.system.exitProcess

fun main(args: Array<String>) {
    try {
        require(args.size == 2) {
            "用法：DependencyBootstrapMain <依赖目录> <依赖清单>"
        }
        DependencyBootstrapDownloader().download(
            dependencyDirectory = Path.of(args[0]),
            manifestFile = Path.of(args[1]),
        )
    } catch (cause: Throwable) {
        System.err.println("首次启动依赖准备失败：${cause.message ?: cause::class.simpleName}")
        exitProcess(1)
    }
}

internal class DependencyBootstrapDownloader(
    private val mirrors: List<String>? = null,
    private val engineOptions: DownloadEngineOptions = DownloadEngineOptions(),
) {
    fun download(
        dependencyDirectory: Path,
        manifestFile: Path,
    ) {
        Files.createDirectories(dependencyDirectory)
        val entries = DependencyManifest.load(manifestFile)
        val missing = entries.filterNot { entry ->
            val cached = dependencyDirectory.resolve("${entry.sha256}.jar")
            runCatching {
                Files.isRegularFile(cached) &&
                    FileIntegrityVerifier.matchesDigests(cached, listOf(entry.digest))
            }.getOrDefault(false)
        }
        if (missing.isEmpty()) return

        val dependencyRequests = missing.map { entry ->
            DownloadRequest(
                destination = dependencyDirectory.resolve("${entry.sha256}.jar"),
                sources = (mirrors ?: entry.repository.mirrors).map { mirror ->
                    mirror.trimEnd('/') + "/" + entry.repositoryPath
                },
                digests = listOf(entry.digest),
                label = entry.fileName,
                verifyExistingDigest = true,
                allowParallelRanges = true,
            )
        }
        FileDownloadEngine(engineOptions).use { engine ->
            engine.downloadAll(dependencyRequests)
        }

        for (entry in entries) {
            val cacheFile = dependencyDirectory.resolve("${entry.sha256}.jar")
            if (!FileIntegrityVerifier.matchesDigests(cacheFile, listOf(entry.digest))) {
                throw DownloadException("依赖缓存校验失败：${entry.fileName}")
            }
        }
    }
}
