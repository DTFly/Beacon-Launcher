package dev.beacon.launcher.infrastructure.accounts

import java.net.URI
import java.util.Base64
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject

internal fun extractProfileSkinUrl(profile: JsonObject): String? {
    val properties = (profile["properties"] as? JsonArray)
        .orEmpty()
        .mapNotNull { it as? JsonObject }
    val encoded = properties
        .firstOrNull { it.stringOrNull("name") == "textures" }
        ?.stringOrNull("value")
        ?: return null
    val decoded = runCatching {
        Base64.getDecoder().decode(encoded).toString(Charsets.UTF_8)
    }.getOrNull() ?: return null
    val document = runCatching {
        authJson.parseToJsonElement(decoded) as? JsonObject
    }.getOrNull() ?: return null
    val skin = (document["textures"] as? JsonObject)?.get("SKIN") as? JsonObject
    return skin?.stringOrNull("url")?.let(::normalizeSkinUrl)
}

internal fun normalizeSkinUrl(raw: String): String? = runCatching {
    val uri = URI(raw)
    val host = uri.host?.takeIf(String::isNotBlank) ?: return@runCatching null
    when {
        uri.scheme.equals("https", ignoreCase = true) -> uri.toString()
        uri.scheme.equals("http", ignoreCase = true) && host.equals("textures.minecraft.net", ignoreCase = true) ->
            URI(
                "https",
                uri.userInfo,
                host,
                uri.port,
                uri.path,
                uri.query,
                uri.fragment,
            ).toString()

        else -> null
    }
}.getOrNull()
