package dev.beacon.launcher.infrastructure.launch

import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull

internal fun JsonArray?.allows(
    environment: LaunchEnvironment,
    features: Map<String, Boolean> = emptyMap(),
): Boolean {
    if (this == null) return true
    var allowed = false
    for (element in this) {
        val rule = element as? JsonObject ?: continue
        if (!rule.matches(environment, features)) continue
        allowed = rule.stringOrNull("action") == "allow"
    }
    return allowed
}

private fun JsonObject.matches(
    environment: LaunchEnvironment,
    features: Map<String, Boolean>,
): Boolean {
    val os = objectOrNull("os")
    if (os != null) {
        val expectedName = os.stringOrNull("name")
        if (expectedName != null && expectedName != environment.osName) return false

        val expectedArch = os.stringOrNull("arch")
        if (expectedArch != null && !archMatches(expectedArch, environment.osArch)) return false

        val versionPattern = os.stringOrNull("version")
        if (versionPattern != null && !Regex(versionPattern).containsMatchIn(environment.osVersion)) {
            return false
        }
    }

    val requiredFeatures = objectOrNull("features") ?: return true
    return requiredFeatures.all { (name, value) ->
        val expected = (value as? JsonPrimitive)?.booleanOrNull ?: return@all false
        (features[name] ?: false) == expected
    }
}

private fun archMatches(expected: String, actual: String): Boolean = when (expected.lowercase()) {
    "x86_64", "amd64" -> actual == "x86_64"
    "x86" -> actual == "x86"
    "arm64", "aarch64" -> actual == "arm64"
    "arm32", "arm" -> actual == "arm32"
    else -> false
}
