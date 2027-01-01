package dev.beacon.launcher.infrastructure.accounts

import dev.beacon.launcher.core.domain.account.AccountService
import dev.beacon.launcher.core.domain.account.MicrosoftLoginSession
import dev.beacon.launcher.core.domain.account.ThirdPartyLoginRequest
import dev.beacon.launcher.core.model.account.AccountAccessGrant
import dev.beacon.launcher.core.model.account.AccountId
import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.account.AccountType

class DefaultAccountService(
    microsoftClientId: String,
    private val credentialStore: CredentialStore = WindowsCredentialStore(),
    http: HttpTransport = JdkHttpTransport(),
) : AccountService {
    private val microsoft = MicrosoftAuthenticator(
        clientId = microsoftClientId,
        http = http,
        credentialStore = credentialStore,
    )
    private val thirdParty = YggdrasilAuthenticator(
        http = http,
        credentialStore = credentialStore,
    )

    override suspend fun loginOffline(username: String): AccountSummary {
        val uuid = OfflineIdentity.uuidFor(username)
        return AccountSummary(
            id = AccountId(uuid.toString()),
            displayName = username,
            type = AccountType.OFFLINE,
        )
    }

    override suspend fun beginMicrosoftLogin(): MicrosoftLoginSession = microsoft.beginLogin()

    override suspend fun completeMicrosoftLogin(session: MicrosoftLoginSession): AccountSummary =
        microsoft.completeLogin(session)

    override suspend fun loginThirdParty(request: ThirdPartyLoginRequest): AccountSummary =
        thirdParty.login(request)

    override suspend fun acquireAccess(account: AccountSummary): AccountAccessGrant =
        when (account.type) {
            AccountType.OFFLINE -> AccountAccessGrant(
                accountId = account.id,
                playerName = account.displayName,
                playerUuid = account.id.value,
                accessToken = "0".toCharArray(),
            )

            AccountType.MICROSOFT -> microsoft.acquireAccess(account)
            AccountType.THIRD_PARTY -> thirdParty.acquireAccess(account)
        }

    override suspend fun remove(account: AccountSummary) {
        when (account.type) {
            AccountType.OFFLINE -> Unit
            AccountType.MICROSOFT -> microsoft.remove(account.id.value)
            AccountType.THIRD_PARTY -> thirdParty.remove(account.id.value)
        }
    }

    override suspend fun resolveSkinUrl(account: AccountSummary): String? = when (account.type) {
        AccountType.OFFLINE -> null
        AccountType.MICROSOFT -> microsoft.resolveSkinUrl(account)
        AccountType.THIRD_PARTY -> thirdParty.resolveSkinUrl(account)
    }
}

