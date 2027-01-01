package dev.beacon.launcher.core.domain.launch

import dev.beacon.launcher.core.domain.account.AccountService
import dev.beacon.launcher.core.model.launch.GameLaunchRequest
import dev.beacon.launcher.core.model.launch.GameSession
import dev.beacon.launcher.core.model.launch.FileCompletionProgress

class LaunchGame(
    private val accountService: AccountService,
    private val gameLauncher: GameLauncher,
    private val fileCompleter: GameFileCompleter,
) {
    suspend fun invoke(
        request: GameLaunchRequest,
        onProgress: (FileCompletionProgress) -> Unit = {},
    ): GameSession {
        fileCompleter.complete(request, onProgress)
        val accessGrant = accountService.acquireAccess(request.account)
        return try {
            gameLauncher.launch(request, accessGrant)
        } finally {
            accessGrant.clear()
        }
    }
}
