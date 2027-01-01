package dev.beacon.launcher.infrastructure.accounts

import dev.beacon.launcher.core.domain.account.AccountAuthenticationException
import dev.beacon.launcher.core.domain.account.MicrosoftLoginSession
import dev.beacon.launcher.core.model.account.AccountAccessGrant
import dev.beacon.launcher.core.model.account.AccountId
import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.account.AccountType
import java.io.IOException
import java.time.Instant
import java.util.concurrent.ConcurrentHashMap
import java.util.logging.Level
import java.util.logging.Logger
import kotlinx.coroutines.delay
import kotlinx.coroutines.CancellationException
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonArray
import kotlinx.serialization.json.putJsonObject

internal data class MicrosoftEndpoints(
    val deviceCode: String = "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode",
    val token: String = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token",
    val xboxLive: String = "https://user.auth.xboxlive.com/user/authenticate",
    val xsts: String = "https://xsts.auth.xboxlive.com/xsts/authorize",
    val minecraftLogin: String = "https://api.minecraftservices.com/authentication/login_with_xbox",
    val entitlements: String = "https://api.minecraftservices.com/entitlements/mcstore",
    val profile: String = "https://api.minecraftservices.com/minecraft/profile",
    val sessionProfile: String = "https://sessionserver.mojang.com/session/minecraft/profile",
)

internal class MicrosoftAuthenticator(
    private val clientId: String,
    private val http: HttpTransport,
    private val credentialStore: CredentialStore,
    private val endpoints: MicrosoftEndpoints = MicrosoftEndpoints(),
    private val nowEpochSeconds: () -> Long = { Instant.now().epochSecond },
    private val pause: suspend (Long) -> Unit = { delay(it) },
) {
    private val accessCache = ConcurrentHashMap<String, CachedMinecraftAccess>()

    suspend fun beginLogin(): MicrosoftLoginSession {
        requireConfiguredClientId()
        val response = requestDeviceCode()
        if (response.status !in 200..299) {
            throw AccountAuthenticationException("无法启动微软设备码登录（HTTP ${response.status}）")
        }
        val document = response.jsonObject(authJson)
        return MicrosoftLoginSession(
            deviceCode = document.requiredString("device_code"),
            userCode = document.requiredString("user_code"),
            verificationUri = document.stringOrNull("verification_uri")
                ?: document.requiredString("verification_url"),
            expiresInSeconds = document.stringOrNull("expires_in")?.toLongOrNull() ?: 900L,
            intervalSeconds = document.stringOrNull("interval")?.toLongOrNull() ?: 5L,
        )
    }

    private suspend fun requestDeviceCode(): HttpResult {
        val fields = mapOf(
            "client_id" to clientId,
            "scope" to OAUTH_SCOPE,
        )
        return authPostForm(endpoints.deviceCode, fields, maxAttempts = 2)
    }

    suspend fun completeLogin(session: MicrosoftLoginSession): AccountSummary {
        val oauth = pollDeviceToken(session)
        val refreshToken = oauth.refreshToken
            ?: throw AccountAuthenticationException("微软登录响应缺少刷新令牌")
        val resolved = resolveMinecraftIdentity(oauth.accessToken)
        credentialStore.put(
            resolved.account.id.value,
            authJson.encodeToString(MicrosoftCredential.serializer(), MicrosoftCredential(refreshToken)),
        )
        cacheAccess(resolved)
        return resolved.account
    }

    suspend fun acquireAccess(account: AccountSummary): AccountAccessGrant {
        if (account.type != AccountType.MICROSOFT) {
            throw AccountAuthenticationException("账户类型不是微软账户")
        }
        val cached = accessCache[account.id.value]
        if (cached != null && cached.expiresAtEpochSeconds > nowEpochSeconds() + 60) {
            return cached.grant(account)
        }
        val resolved = refreshStoredIdentity(account.id.value)
        return resolved.grant()
    }

    suspend fun remove(accountId: String) {
        accessCache.remove(accountId)
        credentialStore.delete(accountId)
    }

    suspend fun resolveSkinUrl(account: AccountSummary): String? {
        account.skinUrl?.let(::normalizeSkinUrl)?.let { return it }
        if (account.type != AccountType.MICROSOFT) return null
        val profileId = account.id.value.replace("-", "")
        try {
            val response = http.get("${endpoints.sessionProfile}/$profileId")
            if (response.status in 200..299) {
                extractProfileSkinUrl(response.jsonObject(authJson))?.let { return it }
            }
        } catch (cause: CancellationException) {
            throw cause
        } catch (cause: Exception) {
            LOGGER.log(Level.FINE, "Public profile skin lookup failed for ${account.id.value}", cause)
        }
        return try {
            refreshStoredIdentity(account.id.value).account.skinUrl
        } catch (cause: CancellationException) {
            throw cause
        } catch (cause: Exception) {
            LOGGER.log(Level.WARNING, "Could not resolve Microsoft skin for ${account.id.value}", cause)
            null
        }
    }

    private suspend fun refreshStoredIdentity(accountId: String): ResolvedMicrosoftAccount {
        val stored = credentialStore.get(accountId)
            ?: throw AccountAuthenticationException("微软账户凭据不存在，请重新登录")
        val credential = runCatching {
            authJson.decodeFromString(MicrosoftCredential.serializer(), stored)
        }.getOrElse { throw AccountAuthenticationException("微软账户凭据格式无效，请重新登录", it) }
        val refreshed = refreshOAuthToken(credential.refreshToken)
        val newRefreshToken = refreshed.refreshToken ?: credential.refreshToken
        val resolved = resolveMinecraftIdentity(refreshed.accessToken)
        credentialStore.put(
            resolved.account.id.value,
            authJson.encodeToString(MicrosoftCredential.serializer(), MicrosoftCredential(newRefreshToken)),
        )
        cacheAccess(resolved)
        return resolved
    }

    private suspend fun pollDeviceToken(session: MicrosoftLoginSession): OAuthTokens {
        requireConfiguredClientId()
        val deadline = nowEpochSeconds() + session.expiresInSeconds.coerceAtLeast(60)
        var intervalSeconds = session.intervalSeconds.coerceAtLeast(1)
        var consecutiveTransientFailures = 0
        while (nowEpochSeconds() < deadline) {
            val response = try {
                http.postForm(
                    endpoints.token,
                    mapOf(
                        "grant_type" to "urn:ietf:params:oauth:grant-type:device_code",
                        "client_id" to clientId,
                        "device_code" to session.deviceCode,
                    ),
                )
            } catch (cause: IOException) {
                consecutiveTransientFailures += 1
                if (consecutiveTransientFailures >= MAX_POLL_TRANSIENT_FAILURES) {
                    throw AccountAuthenticationException("无法确认微软登录结果，请检查网络后重试", cause)
                }
                pause(intervalSeconds * 1_000)
                continue
            }
            if (response.isTransientFailure()) {
                consecutiveTransientFailures += 1
                if (consecutiveTransientFailures >= MAX_POLL_TRANSIENT_FAILURES) {
                    throw AccountAuthenticationException(
                        "微软登录服务暂时不可用（HTTP ${response.status}），请稍后重试",
                    )
                }
                pause(maxOf(intervalSeconds * 1_000, response.retryDelayMillis(intervalSeconds * 1_000)))
                continue
            }
            consecutiveTransientFailures = 0
            if (response.status in 200..299) {
                return parseOAuthTokens(response.body)
            }
            val error = runCatching { response.jsonObject(authJson).stringOrNull("error") }.getOrNull()
            when (error) {
                "authorization_pending" -> Unit
                "slow_down" -> intervalSeconds += 5
                "authorization_declined" -> throw AccountAuthenticationException("用户拒绝了微软登录请求")
                "expired_token" -> throw AccountAuthenticationException("微软登录代码已过期，请重新开始")
                else -> throw AccountAuthenticationException("微软登录失败：${safeOAuthError(response.body)}")
            }
            pause(intervalSeconds * 1_000)
        }
        throw AccountAuthenticationException("微软登录等待超时，请重新开始")
    }

    private suspend fun refreshOAuthToken(refreshToken: String): OAuthTokens {
        val response = authPostForm(
            endpoints.token,
            mapOf(
                "grant_type" to "refresh_token",
                "client_id" to clientId,
                "refresh_token" to refreshToken,
                "scope" to OAUTH_SCOPE,
            ),
        )
        if (response.status !in 200..299) {
            throw AccountAuthenticationException("微软登录已失效，请重新登录：${safeOAuthError(response.body)}")
        }
        return parseOAuthTokens(response.body)
    }

    private suspend fun resolveMinecraftIdentity(oauthAccessToken: String): ResolvedMicrosoftAccount {
        val xboxResponse = authPostJson(
            endpoints.xboxLive,
            buildJsonObject {
                putJsonObject("Properties") {
                    put("AuthMethod", "RPS")
                    put("SiteName", "user.auth.xboxlive.com")
                    put("RpsTicket", "d=$oauthAccessToken")
                }
                put("RelyingParty", "http://auth.xboxlive.com")
                put("TokenType", "JWT")
            }.toString(),
        )
        if (xboxResponse.status !in 200..299) {
            throw AccountAuthenticationException("Xbox Live 身份验证失败（HTTP ${xboxResponse.status}）")
        }
        val xboxJson = xboxResponse.jsonObject(authJson)
        val xboxToken = xboxJson.requiredString("Token")
        val userHash = xboxJson.requiredObject("DisplayClaims")
            .requiredArray("xui")
            .firstObject()
            .requiredString("uhs")

        val xstsResponse = authPostJson(
            endpoints.xsts,
            buildJsonObject {
                putJsonObject("Properties") {
                    put("SandboxId", "RETAIL")
                    putJsonArray("UserTokens") { add(JsonPrimitive(xboxToken)) }
                }
                put("RelyingParty", "rp://api.minecraftservices.com/")
                put("TokenType", "JWT")
            }.toString(),
        )
        if (xstsResponse.status !in 200..299) {
            val xerr = runCatching { xstsResponse.jsonObject(authJson).stringOrNull("XErr")?.toLong() }.getOrNull()
            val reason = when (xerr) {
                2148916233L -> "该微软账户没有 Xbox 账户"
                2148916238L -> "儿童账户需要由家庭管理员批准登录"
                else -> "Xbox XSTS 验证失败（HTTP ${xstsResponse.status}）"
            }
            throw AccountAuthenticationException(reason)
        }
        val xstsToken = xstsResponse.jsonObject(authJson).requiredString("Token")

        val minecraftLoginResponse = authPostJson(
            endpoints.minecraftLogin,
            buildJsonObject {
                put("identityToken", "XBL3.0 x=$userHash;$xstsToken")
            }.toString(),
        )
        if (minecraftLoginResponse.status !in 200..299) {
            throw AccountAuthenticationException("Minecraft 服务登录失败（HTTP ${minecraftLoginResponse.status}）")
        }
        val minecraftJson = minecraftLoginResponse.jsonObject(authJson)
        val minecraftAccessToken = minecraftJson.requiredString("access_token")
        val expiresIn = minecraftJson.stringOrNull("expires_in")?.toLongOrNull() ?: 86_400L

        val entitlementsResponse = authGet(
            endpoints.entitlements,
            mapOf("Authorization" to "Bearer $minecraftAccessToken"),
        )
        if (entitlementsResponse.status !in 200..299) {
            throw AccountAuthenticationException("无法读取 Minecraft 游戏所有权（HTTP ${entitlementsResponse.status}）")
        }
        val items = (entitlementsResponse.jsonObject(authJson)["items"] as? JsonArray).orEmpty()
        val ownsMinecraft = items.any { item ->
            val name = (item as? JsonObject)?.stringOrNull("name")
            name == "product_minecraft" || name == "game_minecraft"
        }
        if (!ownsMinecraft) {
            throw AccountAuthenticationException("该微软账户没有 Minecraft Java 版游戏所有权")
        }

        val profileResponse = authGet(
            endpoints.profile,
            mapOf("Authorization" to "Bearer $minecraftAccessToken"),
        )
        if (profileResponse.status !in 200..299) {
            throw AccountAuthenticationException("该微软账户没有可用的 Minecraft 角色")
        }
        val profile = profileResponse.jsonObject(authJson)
        val profileId = canonicalUuid(profile.requiredString("id"))
        val profileName = profile.requiredString("name")
        val skinUrl = extractSkinUrl(profile)
        return ResolvedMicrosoftAccount(
            account = AccountSummary(
                id = AccountId(profileId),
                displayName = profileName,
                type = AccountType.MICROSOFT,
                skinUrl = skinUrl,
            ),
            minecraftAccessToken = minecraftAccessToken,
            expiresAtEpochSeconds = nowEpochSeconds() + expiresIn,
        )
    }

    private fun cacheAccess(resolved: ResolvedMicrosoftAccount) {
        accessCache[resolved.account.id.value] = CachedMinecraftAccess(
            accessToken = resolved.minecraftAccessToken,
            playerName = resolved.account.displayName,
            playerUuid = resolved.account.id.value,
            expiresAtEpochSeconds = resolved.expiresAtEpochSeconds,
        )
    }

    private suspend fun authPostForm(
        url: String,
        fields: Map<String, String>,
        maxAttempts: Int = 3,
    ): HttpResult = requestOrConnectionFailure {
        requestWithTransientRetry(maxAttempts, pause) { http.postForm(url, fields) }
    }

    private suspend fun authPostJson(url: String, body: String): HttpResult = requestOrConnectionFailure {
        requestWithTransientRetry(pause = pause) { http.postJson(url, body) }
    }

    private suspend fun authGet(url: String, headers: Map<String, String>): HttpResult =
        requestOrConnectionFailure {
            requestWithTransientRetry(pause = pause) { http.get(url, headers) }
        }

    private suspend fun requestOrConnectionFailure(request: suspend () -> HttpResult): HttpResult = try {
        request()
    } catch (cause: IOException) {
        throw AccountAuthenticationException("无法连接微软认证服务，请检查网络后重试", cause)
    }

    private fun parseOAuthTokens(body: String): OAuthTokens {
        val document = authJson.parseToJsonElement(body) as? JsonObject
            ?: throw AccountAuthenticationException("微软登录响应格式无效")
        return OAuthTokens(
            accessToken = document.requiredString("access_token"),
            refreshToken = document.stringOrNull("refresh_token"),
        )
    }

    private fun requireConfiguredClientId() {
        if (clientId.isBlank()) {
            throw AccountAuthenticationException("未配置微软登录客户端 ID")
        }
    }

    private fun safeOAuthError(body: String): String = runCatching {
        val document = authJson.parseToJsonElement(body) as? JsonObject
            ?: return@runCatching "OAuth 请求失败"
        document.stringOrNull("error_description")
            ?: document.stringOrNull("error")
            ?: "OAuth 请求失败"
    }.getOrDefault("OAuth 请求失败")

    private fun extractSkinUrl(profile: JsonObject): String? {
        val skins = (profile["skins"] as? JsonArray).orEmpty().mapNotNull { it as? JsonObject }
        val selected = skins.firstOrNull { it.stringOrNull("state") == "ACTIVE" } ?: skins.firstOrNull()
        return selected?.stringOrNull("url")?.let(::normalizeSkinUrl)
    }

    private data class OAuthTokens(
        val accessToken: String,
        val refreshToken: String?,
    )

    private data class ResolvedMicrosoftAccount(
        val account: AccountSummary,
        val minecraftAccessToken: String,
        val expiresAtEpochSeconds: Long,
    ) {
        fun grant(): AccountAccessGrant = AccountAccessGrant(
            accountId = account.id,
            playerName = account.displayName,
            playerUuid = account.id.value,
            accessToken = minecraftAccessToken.toCharArray(),
        )
    }

    private data class CachedMinecraftAccess(
        val accessToken: String,
        val playerName: String,
        val playerUuid: String,
        val expiresAtEpochSeconds: Long,
    ) {
        fun grant(account: AccountSummary): AccountAccessGrant = AccountAccessGrant(
            accountId = account.id,
            playerName = playerName,
            playerUuid = playerUuid,
            accessToken = accessToken.toCharArray(),
        )
    }

    @Serializable
    private data class MicrosoftCredential(
        val refreshToken: String,
    )

    private companion object {
        const val OAUTH_SCOPE = "XboxLive.signin offline_access"
        const val MAX_POLL_TRANSIENT_FAILURES = 6
        val LOGGER: Logger = Logger.getLogger(MicrosoftAuthenticator::class.java.name)
    }
}

