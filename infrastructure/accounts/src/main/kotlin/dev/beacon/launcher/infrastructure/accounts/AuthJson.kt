package dev.beacon.launcher.infrastructure.accounts

import dev.beacon.launcher.core.domain.account.AccountAuthenticationException
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull

internal val authJson = Json { ignoreUnknownKeys = true }

internal fun HttpResult.jsonObject(json: Json): JsonObject =
    json.parseToJsonElement(body) as? JsonObject
        ?: throw AccountAuthenticationException("认证服务返回了无效 JSON")

internal fun JsonObject.requiredString(key: String): String = stringOrNull(key)
    ?: throw AccountAuthenticationException("认证响应缺少字段：$key")

internal fun JsonObject.requiredObject(key: String): JsonObject = this[key] as? JsonObject
    ?: throw AccountAuthenticationException("认证响应缺少对象：$key")

internal fun JsonObject.requiredArray(key: String): JsonArray = this[key] as? JsonArray
    ?: throw AccountAuthenticationException("认证响应缺少数组：$key")

internal fun JsonArray.firstObject(): JsonObject = firstOrNull() as? JsonObject
    ?: throw AccountAuthenticationException("认证响应中的数组为空")

internal fun JsonObject.stringOrNull(key: String): String? =
    (this[key] as? JsonPrimitive)?.contentOrNull
