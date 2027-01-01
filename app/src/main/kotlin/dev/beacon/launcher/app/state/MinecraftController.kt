package dev.beacon.launcher.app.state

import dev.beacon.launcher.app.logging.LauncherLog
import dev.beacon.launcher.infrastructure.minecraft.directory.MinecraftDirectoryResolver
import dev.beacon.launcher.infrastructure.minecraft.version.MinecraftVersionProvider
import dev.beacon.launcher.library.common.path.PathStandards
import java.nio.file.Files
import java.nio.file.Path
import java.util.logging.Level
import java.util.logging.Logger
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

class MinecraftController(
    private val directoryResolver: MinecraftDirectoryResolver = MinecraftDirectoryResolver(),
    private val scope: CoroutineScope,
    private val launcherLog: LauncherLog? = null,
) {
    private val _state = MutableStateFlow<MinecraftEnvironmentState>(MinecraftEnvironmentState.Loading)
    private var scanJob: Job? = null

    val state: StateFlow<MinecraftEnvironmentState> = _state.asStateFlow()

    fun scan(
        configuredDirectory: String?,
        launcherDirectory: Path,
    ) {
        scanJob?.cancel()
        scanJob = scope.launch {
            _state.value = MinecraftEnvironmentState.Loading
            try {
                val location = withContext(Dispatchers.IO) {
                    directoryResolver.resolve(
                        configuredDirectory = configuredDirectory,
                        launcherDirectory = launcherDirectory,
                    )
                }
                val versions = MinecraftVersionProvider(location.path).installedVersions()
                _state.value = MinecraftEnvironmentState.Ready(
                    directory = location.path.toString(),
                    source = location.source,
                    directoryExists = location.exists,
                    currentDirectory = location.currentDirectory.toString(),
                    officialDirectory = location.officialDirectory.toString(),
                    officialDirectoryExists = Files.isDirectory(location.officialDirectory),
                    versions = versions,
                )
                launcherLog?.info("已扫描 Minecraft 目录：${location.path}，实例 ${versions.size} 个")
            } catch (cause: CancellationException) {
                throw cause
            } catch (cause: Exception) {
                LOGGER.log(Level.WARNING, "Could not inspect the Minecraft directory", cause)
                _state.value = MinecraftEnvironmentState.Failed(
                    directory = configuredDirectory,
                    currentDirectory = PathStandards.display(launcherDirectory.resolve(".minecraft")),
                    officialDirectory = directoryResolver.officialDirectory().toString(),
                    officialDirectoryExists = Files.isDirectory(directoryResolver.officialDirectory()),
                    message = cause.message ?: "无法读取 Minecraft 目录",
                )
                launcherLog?.warning("扫描 Minecraft 目录失败：${locationLabel(configuredDirectory, launcherDirectory)}", cause)
            }
        }
    }

    private fun locationLabel(configuredDirectory: String?, launcherDirectory: Path): String =
        configuredDirectory ?: PathStandards.display(launcherDirectory.resolve(".minecraft"))

    private companion object {
        val LOGGER: Logger = Logger.getLogger(MinecraftController::class.java.name)
    }
}

