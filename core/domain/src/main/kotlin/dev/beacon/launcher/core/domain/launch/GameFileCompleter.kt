package dev.beacon.launcher.core.domain.launch

import dev.beacon.launcher.core.model.launch.FileCompletionProgress
import dev.beacon.launcher.core.model.launch.GameLaunchRequest

interface GameFileCompleter {
    suspend fun complete(
        request: GameLaunchRequest,
        onProgress: (FileCompletionProgress) -> Unit = {},
    )
}
