package dev.beacon.launcher.infrastructure.accounts

import java.nio.charset.StandardCharsets
import java.util.UUID

object OfflineIdentity {
    private val validUsername = Regex("[A-Za-z0-9_]{3,16}")

    fun validateUsername(username: String) {
        require(validUsername.matches(username)) {
            "离线用户名必须为 3–16 位字母、数字或下划线"
        }
    }

    /** Matches Minecraft's UUID.nameUUIDFromBytes("OfflinePlayer:" + name) derivation. */
    fun uuidFor(username: String): UUID {
        validateUsername(username)
        return UUID.nameUUIDFromBytes("OfflinePlayer:$username".toByteArray(StandardCharsets.UTF_8))
    }
}

