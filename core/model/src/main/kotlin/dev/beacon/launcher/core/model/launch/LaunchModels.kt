package dev.beacon.launcher.core.model.launch

import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.config.VersionIsolationMode
import dev.beacon.launcher.core.model.version.VersionId

data class GameLaunchRequest(
    val versionId: VersionId,
    val versionFolderName: String,
    val account: AccountSummary,
    val minecraftDirectory: String,
    val dataDirectory: String,
    val options: GameLaunchOptions,
)

data class GameLaunchOptions(
    val memoryMegabytes: Int,
    val javaPath: String? = null,
    val versionIsolation: VersionIsolationMode = VersionIsolationMode.ENABLED,
    val autoJoinServer: String? = null,
)

data class GameSession(
    val processId: Long,
    val logFile: String,
    val gameDirectory: String,
)

enum class FileCompletionPhase {
    CHECKING,
    DOWNLOADING,
    READY,
}

data class FileCompletionProgress(
    val phase: FileCompletionPhase,
    val completedFiles: Int = 0,
    val totalFiles: Int = 0,
    val currentItem: String? = null,
)
