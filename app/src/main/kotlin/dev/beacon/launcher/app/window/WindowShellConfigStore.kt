package dev.beacon.launcher.app.window

import dev.beacon.launcher.core.model.config.LauncherConfig
import dev.beacon.launcher.core.model.config.MIN_WINDOW_HEIGHT
import dev.beacon.launcher.core.model.config.MIN_WINDOW_WIDTH
import dev.beacon.launcher.core.model.config.WindowSettings
import dev.beacon.launcher.core.domain.config.LauncherConfigRepository
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

internal class WindowShellConfigStore(
    private val repository: LauncherConfigRepository,
    ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) : AutoCloseable {
    private val ioDispatcher = ioDispatcher
    private val scope = CoroutineScope(SupervisorJob() + ioDispatcher)
    private val saveMutex = Mutex()

    @Volatile
    private var latestConfig: LauncherConfig? = null
    private val _config = MutableStateFlow<LauncherConfig?>(null)

    val config: StateFlow<LauncherConfig?> = _config.asStateFlow()

    @Volatile
    private var persistenceEnabled = true
    private var configSaveJob: Job? = null

    fun loadWindowSettings(): WindowSettings {
        return try {
            val loaded = runBlocking(ioDispatcher) {
                repository.load() ?: LauncherConfig().also { repository.save(it) }
            }
            latestConfig = loaded
            _config.value = latestConfig
            persistenceEnabled = true
            latestConfig?.window ?: WindowSettings()
        } catch (_: Exception) {
            latestConfig = null
            _config.value = null
            persistenceEnabled = false
            WindowSettings()
        }
    }

    fun currentConfig(): LauncherConfig? = latestConfig

    @Synchronized
    fun updateConfig(transform: (LauncherConfig) -> LauncherConfig) {
        val updated = transform(latestConfig ?: LauncherConfig())
        latestConfig = updated
        _config.value = updated
        if (persistenceEnabled) {
            configSaveJob?.cancel()
            configSaveJob = scope.launch {
                delay(CONFIG_SAVE_DELAY_MILLIS)
                saveMutex.withLock {
                    saveLatestQuietly()
                }
            }
        }
    }

    fun saveWindowSizeAsync(width: Int, height: Int) {
        if (!persistenceEnabled) return
        updateLatestSize(width, height)
        scope.launch {
            saveMutex.withLock {
                saveLatestQuietly()
            }
        }
    }

    fun saveWindowSizeBlocking(width: Int, height: Int) {
        if (!persistenceEnabled) return
        updateLatestSize(width, height)
        runBlocking(ioDispatcher) {
            saveMutex.withLock {
                saveLatestQuietly()
            }
        }
    }

    override fun close() {
        scope.cancel()
    }

    private fun updateLatestSize(width: Int, height: Int) {
        val current = latestConfig ?: LauncherConfig()
        val updated = current.copy(
            window = WindowSettings(
                width = width.coerceAtLeast(MIN_WINDOW_WIDTH),
                height = height.coerceAtLeast(MIN_WINDOW_HEIGHT),
            ),
        )
        latestConfig = updated
        _config.value = updated
    }

    private suspend fun saveLatestQuietly() {
        if (!persistenceEnabled) return
        val config = latestConfig ?: return
        try {
            repository.save(config)
        } catch (_: Exception) {
            // Saving the window size must never prevent a healthy window from closing.
        }
    }

    private companion object {
        const val CONFIG_SAVE_DELAY_MILLIS = 250L
    }
}
