package dev.beacon.launcher.core.domain.config

import dev.beacon.launcher.core.model.config.LauncherConfig

interface LauncherConfigRepository {
    /** Returns null when no config exists. Invalid files must fail instead of being replaced silently. */
    suspend fun load(): LauncherConfig?

    /** Persists the full document atomically. */
    suspend fun save(config: LauncherConfig)
}

