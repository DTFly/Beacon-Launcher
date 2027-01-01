package dev.beacon.launcher.app.state

import dev.beacon.launcher.core.domain.account.AccountService
import dev.beacon.launcher.core.domain.account.MicrosoftLoginSession
import dev.beacon.launcher.core.domain.account.ThirdPartyLoginRequest
import dev.beacon.launcher.core.model.account.AccountAccessGrant
import dev.beacon.launcher.core.model.account.AccountId
import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.account.AccountType
import dev.beacon.launcher.core.model.config.LauncherConfig
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class AccountControllerTest {
    @Test
    fun `offline login trims username and reports completed login type`() {
        val service = FakeAccountService()
        var config = LauncherConfig()
        val scope = CoroutineScope(Dispatchers.Unconfined + SupervisorJob())
        try {
            val controller = AccountController(service, { config }, { config = it }, scope)

            controller.loginOffline("  Alex_  ")

            assertFalse(controller.state.value.busy)
            assertEquals(AccountType.OFFLINE, controller.state.value.completedLoginType)
            assertEquals(listOf("Alex_"), service.offlineUsernames)
            assertEquals("Alex_", config.accounts.single().displayName)
            assertEquals(config.accounts.single().id.value, config.game.selectedAccountId)
        } finally {
            scope.cancel()
        }
    }

    @Test
    fun `failed offline login keeps input available and returns a specific error`() {
        val service = FakeAccountService(offlineFailure = "离线用户名格式无效")
        var config = LauncherConfig()
        val scope = CoroutineScope(Dispatchers.Unconfined + SupervisorJob())
        try {
            val controller = AccountController(service, { config }, { config = it }, scope)

            controller.loginOffline("bad name")

            assertFalse(controller.state.value.busy)
            assertNull(controller.state.value.completedLoginType)
            assertTrue(controller.state.value.error.orEmpty().startsWith("离线登录失败："))
            assertTrue(config.accounts.isEmpty())
        } finally {
            scope.cancel()
        }
    }

    @Test
    fun `third party login normalizes address fields but keeps password unchanged`() {
        val service = FakeAccountService()
        var config = LauncherConfig()
        val scope = CoroutineScope(Dispatchers.Unconfined + SupervisorJob())
        try {
            val controller = AccountController(service, { config }, { config = it }, scope)

            controller.loginThirdParty(
                ThirdPartyLoginRequest(
                    server = " https://auth.example/api/yggdrasil ",
                    email = " player@example.com ",
                    password = " password ",
                ),
            )

            assertEquals("https://auth.example/api/yggdrasil", service.thirdPartyRequest?.server)
            assertEquals("player@example.com", service.thirdPartyRequest?.email)
            assertEquals(" password ", service.thirdPartyRequest?.password)
            assertEquals(AccountType.THIRD_PARTY, controller.state.value.completedLoginType)
            assertEquals(AccountType.THIRD_PARTY, config.accounts.single().type)
        } finally {
            scope.cancel()
        }
    }

    @Test
    fun `cancel login stops the active operation and clears busy state`() {
        val pendingResult = CompletableDeferred<AccountSummary>()
        val service = FakeAccountService(offlineDeferred = pendingResult)
        val scope = CoroutineScope(Dispatchers.Unconfined + SupervisorJob())
        try {
            val controller = AccountController(service, { LauncherConfig() }, {}, scope)

            controller.loginOffline("Alex_")

            assertTrue(controller.state.value.busy)
            assertEquals(AccountType.OFFLINE, controller.state.value.activeLoginType)

            controller.cancelLogin()

            assertFalse(controller.state.value.busy)
            assertNull(controller.state.value.activeLoginType)
            assertEquals("已取消登录", controller.state.value.message)
        } finally {
            scope.cancel()
        }
    }

    @Test
    fun `removing the selected account clears it from config`() {
        val account = AccountSummary(
            id = AccountId("b50ad385-829d-3141-a216-7e7d7539ba7f"),
            displayName = "Alex_",
            type = AccountType.OFFLINE,
        )
        val service = FakeAccountService()
        var config = LauncherConfig(
            accounts = listOf(account),
            game = dev.beacon.launcher.core.model.config.GameSettings(
                selectedAccountId = account.id.value,
            ),
        )
        val scope = CoroutineScope(Dispatchers.Unconfined + SupervisorJob())
        try {
            val controller = AccountController(service, { config }, { config = it }, scope)

            controller.removeAccount(account)

            assertTrue(config.accounts.isEmpty())
            assertNull(config.game.selectedAccountId)
            assertEquals(listOf(account), service.removedAccounts)
        } finally {
            scope.cancel()
        }
    }

    private class FakeAccountService(
        private val offlineFailure: String? = null,
        private val offlineDeferred: CompletableDeferred<AccountSummary>? = null,
    ) : AccountService {
        val offlineUsernames = mutableListOf<String>()
        val removedAccounts = mutableListOf<AccountSummary>()
        var thirdPartyRequest: ThirdPartyLoginRequest? = null

        override suspend fun loginOffline(username: String): AccountSummary {
            offlineUsernames += username
            if (offlineDeferred != null) return offlineDeferred.await()
            if (offlineFailure != null) throw IllegalArgumentException(offlineFailure)
            return AccountSummary(AccountId("offline-uuid"), username, AccountType.OFFLINE)
        }

        override suspend fun beginMicrosoftLogin(): MicrosoftLoginSession = error("not used")

        override suspend fun completeMicrosoftLogin(session: MicrosoftLoginSession): AccountSummary =
            error("not used")

        override suspend fun loginThirdParty(request: ThirdPartyLoginRequest): AccountSummary {
            thirdPartyRequest = request
            return AccountSummary(
                id = AccountId("third-party-uuid"),
                displayName = "ThirdParty",
                type = AccountType.THIRD_PARTY,
                authServer = request.server,
            )
        }

        override suspend fun acquireAccess(account: AccountSummary): AccountAccessGrant = error("not used")

        override suspend fun remove(account: AccountSummary) {
            removedAccounts += account
        }
    }
}
