package dev.beacon.launcher.core.domain.launch

import dev.beacon.launcher.core.model.account.AccountAccessGrant
import dev.beacon.launcher.core.model.launch.GameLaunchRequest
import dev.beacon.launcher.core.model.launch.GameSession

interface GameLauncher {
    suspend fun launch(request: GameLaunchRequest, accessGrant: AccountAccessGrant): GameSession
}

class GameLaunchException(
    message: String,
    cause: Throwable? = null,
) : Exception(message, cause)
