package dev.beacon.launcher.app.state

import dev.beacon.launcher.app.logging.LauncherLog
import dev.beacon.launcher.core.domain.launch.GameLaunchException
import dev.beacon.launcher.core.domain.launch.LaunchGame
import dev.beacon.launcher.core.model.launch.GameLaunchRequest
import dev.beacon.launcher.core.model.launch.FileCompletionPhase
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

sealed interface GameLaunchState {
    data object Idle : GameLaunchState

    data class Launching(
        val versionName: String,
        val message: String = "正在检查游戏文件…",
    ) : GameLaunchState

    data class Started(
        val versionName: String,
        val processId: Long,
        val logFile: String,
    ) : GameLaunchState

    data class Failed(val message: String) : GameLaunchState
}

class GameLaunchController(
    private val launchGame: LaunchGame,
    private val scope: CoroutineScope,
    private val launcherLog: LauncherLog? = null,
) {
    private val _state = MutableStateFlow<GameLaunchState>(GameLaunchState.Idle)
    private var launchJob: Job? = null

    val state: StateFlow<GameLaunchState> = _state.asStateFlow()

    fun launch(request: GameLaunchRequest) {
        if (launchJob?.isActive == true) return
        val versionName = request.versionFolderName
        _state.value = GameLaunchState.Launching(versionName, "正在检查游戏文件…")
        launchJob = scope.launch {
            launcherLog?.info("准备启动实例：$versionName")
            try {
                val session = withContext(Dispatchers.IO) {
                    launchGame.invoke(request) { progress ->
                        val message = when (progress.phase) {
                            FileCompletionPhase.CHECKING -> progress.currentItem ?: "正在检查游戏文件…"
                            FileCompletionPhase.DOWNLOADING -> when {
                                progress.totalFiles > 0 -> {
                                    val item = progress.currentItem?.let { "：$it" }.orEmpty()
                                    "正在补全文件 ${progress.completedFiles}/${progress.totalFiles}$item"
                                }

                                else -> "正在补全游戏文件…"
                            }

                            FileCompletionPhase.READY -> "文件已就绪，正在启动游戏…"
                        }
                        _state.value = GameLaunchState.Launching(versionName, message)
                    }
                }
                _state.value = GameLaunchState.Started(
                    versionName = versionName,
                    processId = session.processId,
                    logFile = session.logFile,
                )
                launcherLog?.info("游戏已启动：$versionName，进程 ${session.processId}，游戏日志 ${session.logFile}")
            } catch (cause: CancellationException) {
                throw cause
            } catch (cause: GameLaunchException) {
                LOGGER.log(Level.WARNING, "Could not launch Minecraft version $versionName", cause)
                launcherLog?.warning("启动实例失败：$versionName", cause)
                _state.value = GameLaunchState.Failed(cause.message ?: "无法启动游戏")
            } catch (cause: Exception) {
                LOGGER.log(Level.WARNING, "Unexpected failure while launching $versionName", cause)
                launcherLog?.warning("启动实例发生异常：$versionName", cause)
                _state.value = GameLaunchState.Failed(cause.message ?: "无法启动游戏")
            }
        }
    }

    fun clearFeedback() {
        if (launchJob?.isActive != true) {
            _state.value = GameLaunchState.Idle
        }
    }

    private companion object {
        val LOGGER: Logger = Logger.getLogger(GameLaunchController::class.java.name)
    }
}
