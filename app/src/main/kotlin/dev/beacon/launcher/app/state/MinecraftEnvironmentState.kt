package dev.beacon.launcher.app.state

import dev.beacon.launcher.core.model.version.VersionSummary
import dev.beacon.launcher.infrastructure.minecraft.directory.MinecraftDirectorySource

sealed interface MinecraftEnvironmentState {
    data object Loading : MinecraftEnvironmentState

    data class Ready(
        val directory: String,
        val source: MinecraftDirectorySource,
        val directoryExists: Boolean,
        val currentDirectory: String,
        val officialDirectory: String,
        val officialDirectoryExists: Boolean,
        val versions: List<VersionSummary>,
    ) : MinecraftEnvironmentState

    data class Failed(
        val directory: String?,
        val currentDirectory: String,
        val officialDirectory: String,
        val officialDirectoryExists: Boolean,
        val message: String,
    ) : MinecraftEnvironmentState
}

