package dev.beacon.launcher.infrastructure.accounts

import dev.beacon.launcher.core.domain.account.AccountAuthenticationException
import dev.beacon.launcher.core.domain.account.ThirdPartyLoginRequest
import dev.beacon.launcher.core.model.account.AccountAccessGrant
import dev.beacon.launcher.core.model.account.AccountId
import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.account.AccountType
import java.io.IOException
import java.net.URI
import java.util.UUID
import kotlinx.coroutines.CancellationException
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonObject

/** Implements the authlib-injector compatible Yggdrasil authentication API. */
internal class YggdrasilAuthenticator(
    private val http: HttpTransport,
    private val credentialStore: CredentialStore,
) {
    suspend fun login(request: ThirdPartyLoginRequest): AccountSummary {
        val server = resolveServer(request.server)
        val email = request.email.trim()
        if (email.isBlank() || request.password.isEmpty()) {
            throw AccountAuthenticationException("请输入第三方账户邮箱和密码")
        }
        val response = http.postJson(
            "$server/authserver/authenticate",
            buildJsonObject {
                putJsonObject("agent") {
                    put("name", "Minecraft")
                    put("version", 1)
                }
                put("username", email)
                put("password", request.password)
                put("requestUser", true)
            }.toString(),
        )
        if (response.status !in 200..299) {
            val reason = runCatching {
                val error = response.jsonObject(authJson)
                error.stringOrNull("errorMessage") ?: error.stringOrNull("error") ?: "用户名或密码错误"
            }.getOrDefault("用户名或密码错误")
            throw AccountAuthenticationException(reason)
        }

        val document = response.jsonObject(authJson)
        val accessToken = document.requiredString("accessToken")
        val clientToken = document.stringOrNull("clientToken") ?: UUID.randomUUID().toString()
        val profile = (document["selectedProfile"] as? JsonObject)
            ?: (document["availableProfiles"] as? JsonArray)?.firstOrNull() as? JsonObject
            ?: throw AccountAuthenticationException("该第三方账户没有可用角色")
        val profileId = canonicalUuid(profile.requiredString("id"))
        val profileName = profile.requiredString("name")
        val skinUrl = extractSkinUrl(profile) ?: fetchProfileSkinUrl(server, profileId)
        val summary = AccountSummary(
            id = AccountId(profileId),
            displayName = profileName,
            type = AccountType.THIRD_PARTY,
            authServer = server,
            skinUrl = skinUrl,
        )
        credentialStore.put(
            profileId,
            authJson.encodeToString(
                ThirdPartyCredential.serializer(),
                ThirdPartyCredential(
                    accessToken = accessToken,
                    clientToken = clientToken,
                    server = server,
                ),
            ),
        )
        return summary
    }

    suspend fun acquireAccess(account: AccountSummary): AccountAccessGrant {
        if (account.type != AccountType.THIRD_PARTY) {
            throw AccountAuthenticationException("账户类型不是第三方账户")
        }
        val stored = credentialStore.get(account.id.value)
            ?: throw AccountAuthenticationException("第三方账户凭据不存在，请重新登录")
        val credential = runCatching {
            authJson.decodeFromString(ThirdPartyCredential.serializer(), stored)
        }.getOrElse { throw AccountAuthenticationException("第三方账户凭据格式无效，请重新登录", it) }
        if (account.authServer != credential.server) {
            throw AccountAuthenticationException("第三方账户的认证服务器信息不匹配")
        }
        return AccountAccessGrant(
            accountId = account.id,
            playerName = account.displayName,
            playerUuid = account.id.value,
            accessToken = credential.accessToken.toCharArray(),
        )
    }

    suspend fun remove(accountId: String) {
        credentialStore.delete(accountId)
    }

    suspend fun resolveSkinUrl(account: AccountSummary): String? {
        account.skinUrl?.let(::normalizeSkinUrl)?.let { return it }
        val server = account.authServer ?: return null
        return fetchProfileSkinUrl(
            server = server.trimEnd('/'),
            profileId = account.id.value,
        )
    }

    private suspend fun resolveServer(rawServer: String): String {
        val candidate = rawServer.trim().trimEnd('/')
        if (candidate.isBlank()) throw AccountAuthenticationException("第三方认证服务器地址无效")
        val withScheme = if (candidate.contains("://")) candidate else "https://$candidate"
        val uri = runCatching { URI.create(withScheme) }.getOrNull()
            ?: throw AccountAuthenticationException("第三方认证服务器地址无效")
        val normalized = normalizedBase(uri)
        if (uri.rawPath.orEmpty().trim('/').isEmpty()) {
            discoverApiLocation(uri)?.let { return it }
        }
        return normalized
    }

    private suspend fun fetchProfileSkinUrl(server: String, profileId: String): String? {
        return try {
            val response = http.get(
                "$server/sessionserver/session/minecraft/profile/${profileId.replace("-", "")}",
            )
            if (response.status in 200..299) {
                extractProfileSkinUrl(response.jsonObject(authJson))
            } else {
                null
            }
        } catch (cause: CancellationException) {
            throw cause
        } catch (_: Exception) {
            null
        }
    }

    private fun extractSkinUrl(profile: JsonObject): String? = extractProfileSkinUrl(profile)

    private fun normalizedBase(uri: URI): String {
        val scheme = uri.scheme?.lowercase()
        val host = uri.host ?: throw AccountAuthenticationException("第三方认证服务器地址无效")
        if (scheme != "https" && !(scheme == "http" && host in LOCAL_HOSTS)) {
            throw AccountAuthenticationException("第三方登录必须使用 HTTPS（本机测试地址除外）")
        }
        if (uri.userInfo != null || uri.query != null || uri.fragment != null) {
            throw AccountAuthenticationException("第三方认证服务器地址不能包含用户信息、查询参数或片段")
        }
        val path = uri.rawPath.orEmpty()
            .trimEnd('/')
            .removeSuffix("/authenticate")
            .removeSuffix("/authserver")
            .trimEnd('/')
        val port = if (uri.port >= 0) ":${uri.port}" else ""
        return buildString {
            append(scheme)
            append("://")
            append(host)
            append(port)
            if (path.isNotBlank()) append(path)
        }
    }

    private suspend fun discoverApiLocation(uri: URI): String? {
        val scheme = uri.scheme?.lowercase() ?: return null
        val host = uri.host ?: return null
        val port = if (uri.port >= 0) ":${uri.port}" else ""
        val origin = "$scheme://$host$port/"
        val response = try {
            requestWithTransientRetry(maxAttempts = 2) { http.get(origin) }
        } catch (cause: IOException) {
            throw AccountAuthenticationException("无法连接第三方认证服务器", cause)
        }
        if (response.status !in 200..299) return null
        val location = response.headers.entries
            .firstOrNull { (name, _) -> name.equals("X-Authlib-Injector-API-Location", ignoreCase = true) }
            ?.value
            ?.firstOrNull()
            ?.trim()
            ?.takeIf(String::isNotEmpty)
            ?: return null
        val apiUri = runCatching { URI(origin).resolve(location) }.getOrNull() ?: return null
        return normalizedBase(apiUri)
    }

    @Serializable
    private data class ThirdPartyCredential(
        val accessToken: String,
        val clientToken: String,
        val server: String,
    )

    private companion object {
        val LOCAL_HOSTS = setOf("localhost", "127.0.0.1", "::1")
    }
}

