package dev.beacon.launcher.infrastructure.accounts

import dev.beacon.launcher.core.domain.account.AccountAuthenticationException
import dev.beacon.launcher.core.domain.account.ThirdPartyLoginRequest
import dev.beacon.launcher.core.model.account.AccountType
import java.util.Base64
import kotlinx.coroutines.runBlocking
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.Test

class YggdrasilAuthenticatorTest {
    @Test
    fun `bare LittleSkin host resolves its Yggdrasil API through ALI`() = runBlocking {
        var authenticateUrl = ""
        val http = FakeHttpTransport { method, url, _ ->
            when {
                method == "GET" && url == "https://littleskin.cn/" -> HttpResult(
                    200,
                    body = "",
                    headers = mapOf(
                        "X-Authlib-Injector-API-Location" to listOf("/api/yggdrasil"),
                    ),
                )

                url == "https://littleskin.cn/api/yggdrasil/authserver/authenticate" -> {
                    authenticateUrl = url
                    HttpResult(
                        200,
                        """
                            {
                              "accessToken": "littleskin-access",
                              "clientToken": "client-token",
                              "selectedProfile": {
                                "id": "fedcba98765432100123456789abcdef",
                                "name": "LittlePlayer"
                              }
                            }
                        """.trimIndent(),
                    )
                }

                else -> error("Unexpected request: $method $url")
            }
        }
        val authenticator = YggdrasilAuthenticator(http, MemoryCredentialStore())

        val account = authenticator.login(
            ThirdPartyLoginRequest(
                server = "littleskin.cn",
                email = "player@example.com",
                password = "password",
            ),
        )

        assertEquals("https://littleskin.cn/api/yggdrasil/authserver/authenticate", authenticateUrl)
        assertEquals("https://littleskin.cn/api/yggdrasil", account.authServer)
        assertEquals("LittlePlayer", account.displayName)
    }

    @Test
    fun `authlib injector compatible login stores profile and access token separately`() = runBlocking {
        val store = MemoryCredentialStore()
        var authenticateUrl = ""
        val texturePayload = Base64.getEncoder().encodeToString(
            """{"textures":{"SKIN":{"url":"https://textures.example/skin.png"}}}""".toByteArray(),
        )
        val http = FakeHttpTransport { _, url, _ ->
            when (url) {
                "https://auth.example/api/yggdrasil/authserver/authenticate" -> {
                    authenticateUrl = url
                    HttpResult(
                        200,
                        """
                            {
                              "accessToken": "third-party-access",
                              "clientToken": "client-token",
                              "selectedProfile": {
                                "id": "fedcba98765432100123456789abcdef",
                                "name": "YggPlayer"
                              }
                            }
                        """.trimIndent(),
                    )
                }

                "https://auth.example/api/yggdrasil/sessionserver/session/minecraft/profile/fedcba98765432100123456789abcdef" ->
                    HttpResult(
                        200,
                        """
                            {
                              "id": "fedcba98765432100123456789abcdef",
                              "name": "YggPlayer",
                              "properties": [
                                { "name": "textures", "value": "$texturePayload" }
                              ]
                            }
                        """.trimIndent(),
                    )

                else -> HttpResult(404, "")
            }
        }
        val authenticator = YggdrasilAuthenticator(http, store)

        val account = authenticator.login(
            ThirdPartyLoginRequest(
                server = "https://auth.example/api/yggdrasil/authserver/",
                email = "player@example.com",
                password = "password",
            ),
        )

        assertEquals("https://auth.example/api/yggdrasil/authserver/authenticate", authenticateUrl)
        assertEquals("https://auth.example/api/yggdrasil", account.authServer)
        assertEquals("fedcba98-7654-3210-0123-456789abcdef", account.id.value)
        assertEquals("YggPlayer", account.displayName)
        assertEquals(AccountType.THIRD_PARTY, account.type)
        assertEquals("https://textures.example/skin.png", account.skinUrl)
        val grant = authenticator.acquireAccess(account)
        assertEquals("third-party-access", grant.revealAccessToken())
        grant.clear()
        assertEquals(account.id.value, store.values.keys.single())
    }

    @Test
    fun `remote third party login requires https`() {
        val authenticator = YggdrasilAuthenticator(
            FakeHttpTransport { _, _, _ -> error("network must not be reached") },
            MemoryCredentialStore(),
        )

        assertThrows(AccountAuthenticationException::class.java) {
            runBlocking {
                authenticator.login(ThirdPartyLoginRequest("http://auth.example", "user", "password"))
            }
        }
    }
}

