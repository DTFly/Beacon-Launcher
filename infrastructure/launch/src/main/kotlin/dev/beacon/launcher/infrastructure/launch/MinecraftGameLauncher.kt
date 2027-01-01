package dev.beacon.launcher.infrastructure.launch

import dev.beacon.launcher.core.domain.launch.GameLaunchException
import dev.beacon.launcher.core.domain.launch.GameLauncher
import dev.beacon.launcher.core.model.account.AccountAccessGrant
import dev.beacon.launcher.core.model.config.VersionIsolationMode
import dev.beacon.launcher.core.model.launch.GameLaunchRequest
import dev.beacon.launcher.core.model.launch.GameSession
import dev.beacon.launcher.library.common.path.PathStandards
import java.io.IOException
import java.nio.file.Files
import java.nio.file.Path
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

class MinecraftGameLauncher internal constructor(
    private val environment: LaunchEnvironment,
    private val ioDispatcher: CoroutineDispatcher,
) : GameLauncher {
    constructor() : this(LaunchEnvironment.current(), Dispatchers.IO)

    constructor(ioDispatcher: CoroutineDispatcher) : this(LaunchEnvironment.current(), ioDispatcher)

    private val javaRuntimeLocator = JavaRuntimeLocator(environment)

    override suspend fun launch(
        request: GameLaunchRequest,
        accessGrant: AccountAccessGrant,
    ): GameSession = withContext(ioDispatcher) {
        try {
            startGameProcess(prepareLaunch(request, accessGrant))
        } catch (cause: CancellationException) {
            throw cause
        } catch (cause: GameLaunchException) {
            throw cause
        } catch (cause: Exception) {
            throw GameLaunchException("准备启动时发生错误：${cause.message ?: cause::class.simpleName}", cause)
        }
    }

    internal fun prepareLaunch(
        request: GameLaunchRequest,
        accessGrant: AccountAccessGrant,
    ): LaunchPlan {
        val folderName = request.versionFolderName
        if (
            folderName.isBlank() ||
            Path.of(folderName).nameCount != 1 ||
            folderName in setOf(".", "..")
        ) {
            throw GameLaunchException("版本文件夹名称无效：$folderName")
        }

        val minecraftDirectory = PathStandards.normalize(Path.of(request.minecraftDirectory))
        val dataDirectory = PathStandards.normalize(Path.of(request.dataDirectory))
        val versionsDirectory = minecraftDirectory.resolve("versions")
        val versionDirectory = PathStandards.normalize(versionsDirectory.resolve(folderName))
        if (!Files.isDirectory(versionDirectory)) {
            throw GameLaunchException("未找到版本文件夹：$versionDirectory")
        }

        val manifest = MinecraftVersionManifestLoader(minecraftDirectory).load(folderName)
        val gameDirectory = resolveGameDirectory(
            mode = request.options.versionIsolation,
            minecraftDirectory = minecraftDirectory,
            versionDirectory = versionDirectory,
        )
        Files.createDirectories(gameDirectory)

        val librariesDirectory = PathStandards.normalize(minecraftDirectory.resolve("libraries"))
        val assetsDirectory = PathStandards.normalize(minecraftDirectory.resolve("assets"))
        val assetIndex = assetsDirectory.resolve("indexes").resolve("${manifest.assetIndexId}.json")
        if (!Files.isRegularFile(assetIndex)) {
            throw GameLaunchException(
                "当前 .minecraft 缺少资源索引，无法启动。请选择包含完整游戏的目录，或先补全该版本的 assets：$assetIndex",
            )
        }

        val java = javaRuntimeLocator.locate(
            customPath = request.options.javaPath,
            requiredMajorVersion = manifest.javaMajorVersion,
            minecraftDirectory = minecraftDirectory,
        )
        val features = mapOf("is_quick_play_multiplayer" to !request.options.autoJoinServer.isNullOrBlank())
        val libraries = LibraryResolver(environment, features).resolve(manifest.libraries, librariesDirectory)
        val versionJars = resolveVersionJars(versionDirectory, manifest)
        val classpath = (libraries.classpath + versionJars)
            .map(PathStandards::normalize)
            .distinct()
        validateFiles(classpath, minecraftDirectory, "游戏库")
        validateFiles(libraries.nativeJars, minecraftDirectory, "本地库")

        val nativesDirectory = NativeLibraryExtractor.instanceDirectory(dataDirectory, folderName)
        NativeLibraryExtractor.extract(
            nativeJars = libraries.nativeJars,
            destination = nativesDirectory,
            cacheKey = nativeCacheKey(libraries.nativeJars),
        )
        val gameLogFile = gameDirectory.resolve("logs/latest.log")

        val plan = LaunchCommandBuilder(environment).build(
            LaunchPlanInput(
                manifest = manifest,
                request = request,
                accessGrant = accessGrant,
                java = java,
                versionDirectory = versionDirectory,
                versionJars = versionJars,
                libraryJars = libraries.classpath,
                nativesDirectory = nativesDirectory,
                librariesDirectory = librariesDirectory,
                assetsDirectory = assetsDirectory,
                gameDirectory = gameDirectory,
                logFile = gameLogFile,
            ),
        )

        return plan
    }

    private fun startGameProcess(plan: LaunchPlan): GameSession {
        val process = try {
            ProcessBuilder(plan.command)
                .directory(plan.gameDirectory.toFile())
                .redirectOutput(ProcessBuilder.Redirect.DISCARD)
                .redirectError(ProcessBuilder.Redirect.DISCARD)
                .start()
        } catch (cause: IOException) {
            throw GameLaunchException("无法启动 Minecraft 进程：${cause.message ?: "未知错误"}", cause)
        }
        return GameSession(
            processId = process.pid(),
            logFile = plan.logFile.toString(),
            gameDirectory = plan.gameDirectory.toString(),
        )
    }

    private fun resolveGameDirectory(
        mode: VersionIsolationMode,
        minecraftDirectory: Path,
        versionDirectory: Path,
    ): Path {
        val isolate = when (mode) {
            VersionIsolationMode.ENABLED -> true
            VersionIsolationMode.DISABLED -> false
        }
        return if (isolate) versionDirectory else minecraftDirectory
    }

    private fun resolveVersionJars(
        versionDirectory: Path,
        manifest: LoadedVersionManifest,
    ): List<Path> {
        val directJars = directJars(versionDirectory)
        if (directJars.isNotEmpty()) {
            return orderVersionJars(directJars, manifest.jarId ?: versionDirectory.fileName.toString())
        }

        for (parent in manifest.versionFolders.dropLast(1).asReversed()) {
            val parentJars = directJars(parent)
            if (parentJars.isNotEmpty()) {
                return orderVersionJars(parentJars, manifest.jarId ?: parent.fileName.toString())
            }
        }
        throw GameLaunchException(
            "当前版本缺少客户端 jar，无法启动。请选择包含完整游戏的目录，或先补全版本：$versionDirectory",
        )
    }

    private fun directJars(directory: Path): List<Path> {
        if (!Files.isDirectory(directory)) return emptyList()
        return Files.newDirectoryStream(directory, "*.jar").use { jars ->
            jars.filter(Files::isRegularFile)
                .map(PathStandards::normalize)
                .sortedBy { it.fileName.toString().lowercase() }
        }
    }

    private fun orderVersionJars(jars: List<Path>, primaryJarId: String): List<Path> {
        val primaryName = "$primaryJarId.jar"
        return jars.sortedWith(
            compareBy<Path> { if (it.fileName.toString().equals(primaryName, ignoreCase = true)) 1 else 0 }
                .thenBy { it.fileName.toString().lowercase() },
        )
    }

    private fun validateFiles(files: List<Path>, baseDirectory: Path, label: String) {
        val missing = files.filterNot(Files::isRegularFile)
        if (missing.isEmpty()) return
        val preview = missing.take(3).joinToString("、") { path ->
            runCatching { baseDirectory.relativize(path).toString() }.getOrDefault(path.toString())
        }
        val suffix = if (missing.size > 3) " 等 ${missing.size} 个文件" else ""
        throw GameLaunchException(
            "当前 .minecraft 缺少$label，无法启动。请选择包含完整游戏的目录，或先补全该版本：$preview$suffix",
        )
    }

    private fun nativeCacheKey(nativeJars: List<Path>): String {
        val digest = java.security.MessageDigest.getInstance("SHA-256")
        for (jar in nativeJars) {
            digest.update(jar.toString().lowercase().toByteArray(Charsets.UTF_8))
            digest.update(0.toByte())
            digest.update(Files.size(jar).toString().toByteArray(Charsets.UTF_8))
            digest.update(0.toByte())
            digest.update(Files.getLastModifiedTime(jar).toMillis().toString().toByteArray(Charsets.UTF_8))
            digest.update(0.toByte())
        }
        return digest.digest().take(8).joinToString("") { byte ->
            (byte.toInt() and 0xFF).toString(16).padStart(2, '0')
        }
    }

}
