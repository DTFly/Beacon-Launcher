package dev.beacon.launcher.app.state

import dev.beacon.launcher.core.domain.config.LauncherConfigRepository
import dev.beacon.launcher.core.model.config.LauncherConfig
import dev.beacon.launcher.infrastructure.configuration.ConfigFileException
import java.nio.file.Path
import java.util.logging.Level
import java.util.logging.Logger
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

class LauncherController(
    private val configFile: Path,
    private val configRepository: LauncherConfigRepository,
    private val scope: CoroutineScope,
) {
    private val operationMutex = Mutex()
    private val _state = MutableStateFlow<LauncherApplicationState>(LauncherApplicationState.Loading)
    private var saveJob: Job? = null

    val state: StateFlow<LauncherApplicationState> = _state.asStateFlow()

    fun load() {
        scope.launch {
            operationMutex.withLock {
                _state.value = LauncherApplicationState.Loading
                try {
                    val config = configRepository.load() ?: LauncherConfig().also { configRepository.save(it) }
                    _state.value = LauncherApplicationState.Ready(
                        config = config,
                        configFile = configFile,
                    )
                } catch (cause: Exception) {
                    LOGGER.log(Level.SEVERE, "Could not load launcher config at $configFile", cause)
                    _state.value = LauncherApplicationState.Failed(
                        configFile = configFile,
                        summary = failureSummary(cause),
                        detail = cause.message ?: cause::class.simpleName.orEmpty(),
                    )
                }
            }
        }
    }

    fun save(config: LauncherConfig) {
        val ready = _state.value as? LauncherApplicationState.Ready ?: return
        if (ready.config == config) return

        _state.value = ready.copy(
            config = config,
            persistence = PersistenceState.Saving,
        )
        saveJob?.cancel()
        saveJob = scope.launch {
            operationMutex.withLock {
                val latest = (_state.value as? LauncherApplicationState.Ready)?.config ?: return@withLock
                try {
                    configRepository.save(latest)
                    val current = _state.value as? LauncherApplicationState.Ready
                    if (current?.config == latest) {
                        _state.value = current.copy(persistence = PersistenceState.Saved)
                    }
                } catch (cause: CancellationException) {
                    throw cause
                } catch (cause: Exception) {
                    LOGGER.log(Level.WARNING, "Could not save launcher config at $configFile", cause)
                    val current = _state.value as? LauncherApplicationState.Ready
                    if (current?.config == latest) {
                        _state.value = current.copy(
                            persistence = PersistenceState.Failed(
                                cause.message ?: "无法写入配置文件",
                            ),
                        )
                    }
                }
            }
        }
    }

    private fun failureSummary(cause: Exception): String = when (cause) {
        is ConfigFileException -> "配置文件无法读取或格式不正确"
        else -> "启动器初始化失败"
    }

    private companion object {
        val LOGGER: Logger = Logger.getLogger(LauncherController::class.java.name)
    }
}
