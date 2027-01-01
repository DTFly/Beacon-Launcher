package dev.beacon.launcher.app.state

import dev.beacon.launcher.core.model.config.LauncherConfig
import java.nio.file.Path

sealed interface LauncherApplicationState {
    data object Loading : LauncherApplicationState

    data class Ready(
        val config: LauncherConfig,
        val configFile: Path,
        val persistence: PersistenceState = PersistenceState.Idle,
    ) : LauncherApplicationState

    data class Failed(
        val configFile: Path,
        val summary: String,
        val detail: String,
    ) : LauncherApplicationState
}

sealed interface PersistenceState {
    data object Idle : PersistenceState
    data object Saving : PersistenceState
    data object Saved : PersistenceState
    data class Failed(val message: String) : PersistenceState
}
