package dev.beacon.launcher.core.domain.account

import dev.beacon.launcher.core.model.account.AccountAccessGrant
import dev.beacon.launcher.core.model.account.AccountSummary

interface AccountService {
    suspend fun loginOffline(username: String): AccountSummary

    suspend fun beginMicrosoftLogin(): MicrosoftLoginSession

    suspend fun completeMicrosoftLogin(session: MicrosoftLoginSession): AccountSummary

    suspend fun loginThirdParty(request: ThirdPartyLoginRequest): AccountSummary

    suspend fun acquireAccess(account: AccountSummary): AccountAccessGrant

    suspend fun remove(account: AccountSummary)

    suspend fun resolveSkinUrl(account: AccountSummary): String? = account.skinUrl
}

data class MicrosoftLoginSession(
    val deviceCode: String,
    val userCode: String,
    val verificationUri: String,
    val expiresInSeconds: Long,
    val intervalSeconds: Long,
)

data class ThirdPartyLoginRequest(
    val server: String,
    val email: String,
    val password: String,
)

class AccountAuthenticationException(
    message: String,
    cause: Throwable? = null,
) : Exception(message, cause)

