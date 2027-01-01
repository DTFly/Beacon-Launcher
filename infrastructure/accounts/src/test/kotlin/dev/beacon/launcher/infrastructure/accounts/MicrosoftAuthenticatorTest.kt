package dev.beacon.launcher.infrastructure.accounts

import dev.beacon.launcher.core.model.account.AccountType
import dev.beacon.launcher.core.model.account.AccountId
import dev.beacon.launcher.core.model.account.AccountSummary
import java.io.IOException
import kotlinx.coroutines.runBlocking
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class MicrosoftAuthenticatorTest {
    @Test
    fun `device code request retries once after a transient network error`() = runBlocking {
        var requests = 0
        val http = FakeHttpTransport { _, _, _ ->
            requests += 1
            if (requests == 1) throw IOException("request timed out")
            ok(
                """{"device_code":"device-secret","user_code":"ABCD-EFGH","verification_uri":"https://login.example/device","expires_in":900,"interval":5}""",
            )
        }
        val authenticator = MicrosoftAuthenticator(
            clientId = "test-client",
            http = http,
            credentialStore = MemoryCredentialStore(),
            endpoints = MicrosoftEndpoints(deviceCode = "https://device.test"),
            pause = {},
        )

        val session = authenticator.beginLogin()

        assertEquals(2, requests)
        assertEquals("ABCD-EFGH", session.userCode)
    }

    @Test
    fun `login recovers from transient token and Xbox failures after browser authorization`() = runBlocking {
        var tokenCalls = 0
        var xboxCalls = 0
        val http = FakeHttpTransport { _, url, _ ->
            when (url) {
                "https://device.test" -> ok(
                    """{"device_code":"device-secret","user_code":"ABCD-EFGH","verification_uri":"https://login.example/device","expires_in":900,"interval":1}""",
                )

                "https://token.test" -> {
                    tokenCalls += 1
                    if (tokenCalls == 1) throw IOException("request timed out")
                    ok("{\"access_token\":\"oauth-login\",\"refresh_token\":\"refresh-1\"}")
                }

                "https://xbox.test" -> {
                    xboxCalls += 1
                    if (xboxCalls == 1) HttpResult(503, "temporarily unavailable") else ok(
                        """{"Token":"xbl-token","DisplayClaims":{"xui":[{"uhs":"user-hash"}]}}""",
                    )
                }

                "https://xsts.test" -> ok("{\"Token\":\"xsts-token\"}")
                "https://login.test" -> ok("{\"access_token\":\"minecraft-access\",\"expires_in\":86400}")
                "https://entitlements.test" -> ok("{\"items\":[{\"name\":\"game_minecraft\"}]}")
                "https://profile.test" -> ok(
                    """
                    {
                      "id": "00112233445566778899aabbccddeeff",
                      "name": "Alex",
                      "skins": [
                        {
                          "id": "skin-id",
                          "state": "ACTIVE",
                          "url": "https://textures.minecraft.net/texture/example"
                        }
                      ]
                    }
                    """.trimIndent(),
                )

                else -> error("Unexpected request: $url")
            }
        }
        val authenticator = MicrosoftAuthenticator(
            clientId = "test-client",
            http = http,
            credentialStore = MemoryCredentialStore(),
            endpoints = testEndpoints(),
            pause = {},
        )

        val account = authenticator.completeLogin(authenticator.beginLogin())

        assertEquals(2, tokenCalls)
        assertEquals(2, xboxCalls)
        assertEquals("Alex", account.displayName)
        assertEquals("https://textures.minecraft.net/texture/example", account.skinUrl)
    }

    @Test
    fun `resolves skin for a legacy Microsoft account through refresh token`() = runBlocking {
        val accountId = "00112233-4455-6677-8899-aabbccddeeff"
        val store = MemoryCredentialStore()
        store.put(accountId, "{\"refreshToken\":\"refresh-old\"}")
        val http = FakeHttpTransport { _, url, _ ->
            when (url) {
                "https://session-profile.test/00112233445566778899aabbccddeeff" -> HttpResult(404, "")
                "https://token.test" -> ok(
                    "{\"access_token\":\"oauth-refresh\",\"refresh_token\":\"refresh-new\"}",
                )

                "https://xbox.test" -> ok(
                    "{\"Token\":\"xbl-token\",\"DisplayClaims\":{\"xui\":[{\"uhs\":\"user-hash\"}]}}",
                )

                "https://xsts.test" -> ok("{\"Token\":\"xsts-token\"}")
                "https://login.test" -> ok("{\"access_token\":\"minecraft-access\",\"expires_in\":86400}")
                "https://entitlements.test" -> ok("{\"items\":[{\"name\":\"game_minecraft\"}]}")
                "https://profile.test" -> ok(
                    """
                    {
                      "id": "00112233445566778899aabbccddeeff",
                      "name": "Alex",
                      "skins": [
                        {
                          "id": "skin-id",
                          "state": "ACTIVE",
                          "url": "https://textures.minecraft.net/texture/resolved"
                        }
                      ]
                    }
                    """.trimIndent(),
                )

                else -> error("Unexpected request: $url")
            }
        }
        val authenticator = MicrosoftAuthenticator(
            clientId = "test-client",
            http = http,
            credentialStore = store,
            endpoints = testEndpoints(),
            pause = {},
        )

        val skinUrl = authenticator.resolveSkinUrl(
            AccountSummary(
                id = AccountId(accountId),
                displayName = "Alex",
                type = AccountType.MICROSOFT,
            ),
        )

        assertEquals("https://textures.minecraft.net/texture/resolved", skinUrl)
        assertTrue(store.values.getValue(accountId).contains("refresh-new"))
    }

    @Test
    fun `device login completes Xbox and Minecraft chain and refreshes from credential store`() = runBlocking {
        val store = MemoryCredentialStore()
        var refreshCount = 0
        val http = FakeHttpTransport { method, url, body ->
            when (url) {
                "https://device.test" -> ok(
                    """{"device_code":"device-secret","user_code":"ABCD-EFGH","verification_uri":"https://login.example/device","expires_in":900,"interval":1}""",
                )

                "https://token.test" -> {
                    if ("refresh_token=refresh-1" in body || "refresh_token=refresh-2" in body) {
                        refreshCount += 1
                        ok("{\"access_token\":\"oauth-$refreshCount\",\"refresh_token\":\"refresh-2\"}")
                    } else {
                        ok("{\"access_token\":\"oauth-login\",\"refresh_token\":\"refresh-1\"}")
                    }
                }

                "https://xbox.test" -> ok(
                    """{"Token":"xbl-token","DisplayClaims":{"xui":[{"uhs":"user-hash"}]}}""",
                )

                "https://xsts.test" -> ok("{\"Token\":\"xsts-token\"}")
                "https://login.test" -> ok("{\"access_token\":\"minecraft-access\",\"expires_in\":86400}")
                "https://entitlements.test" -> ok("{\"items\":[{\"name\":\"game_minecraft\"}]}")
                "https://profile.test" -> ok("{\"id\":\"00112233445566778899aabbccddeeff\",\"name\":\"Alex\"}")
                else -> error("Unexpected request: $method $url")
            }
        }
        val endpoints = MicrosoftEndpoints(
            deviceCode = "https://device.test",
            token = "https://token.test",
            xboxLive = "https://xbox.test",
            xsts = "https://xsts.test",
            minecraftLogin = "https://login.test",
            entitlements = "https://entitlements.test",
            profile = "https://profile.test",
        )
        val authenticator = MicrosoftAuthenticator(
            clientId = "test-client",
            http = http,
            credentialStore = store,
            endpoints = endpoints,
            nowEpochSeconds = { 1_000L },
            pause = {},
        )

        val session = authenticator.beginLogin()
        val account = authenticator.completeLogin(session)

        assertEquals("ABCD-EFGH", session.userCode)
        assertEquals("00112233-4455-6677-8899-aabbccddeeff", account.id.value)
        assertEquals("Alex", account.displayName)
        assertEquals(AccountType.MICROSOFT, account.type)
        assertTrue("refresh-1" in store.values.getValue(account.id.value))
        assertFalse("minecraft-access" in store.values.getValue(account.id.value))

        val cachedGrant = authenticator.acquireAccess(account)
        assertEquals("minecraft-access", cachedGrant.revealAccessToken())
        cachedGrant.clear()

        val restarted = MicrosoftAuthenticator(
            clientId = "test-client",
            http = http,
            credentialStore = store,
            endpoints = endpoints,
            nowEpochSeconds = { 2_000L },
            pause = {},
        )
        val refreshedGrant = restarted.acquireAccess(account)
        assertEquals("minecraft-access", refreshedGrant.revealAccessToken())
        refreshedGrant.clear()
        assertEquals(1, refreshCount)
        assertTrue("refresh-2" in store.values.getValue(account.id.value))

        restarted.remove(account.id.value)
        assertNull(store.get(account.id.value))
    }

    private fun testEndpoints() = MicrosoftEndpoints(
        deviceCode = "https://device.test",
        token = "https://token.test",
        xboxLive = "https://xbox.test",
        xsts = "https://xsts.test",
        minecraftLogin = "https://login.test",
        entitlements = "https://entitlements.test",
        profile = "https://profile.test",
        sessionProfile = "https://session-profile.test",
    )

    private fun ok(body: String) = HttpResult(200, body)
}

