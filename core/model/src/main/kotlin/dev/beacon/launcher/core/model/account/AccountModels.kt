package dev.beacon.launcher.core.model.account

@JvmInline
value class AccountId(val value: String) {
    init {
        require(value.isNotBlank()) { "Account id must not be blank" }
    }
}

data class AccountSummary(
    val id: AccountId,
    val displayName: String,
    val type: AccountType,
    val authServer: String? = null,
    val skinUrl: String? = null,
)

enum class AccountType {
    MICROSOFT,
    OFFLINE,
    THIRD_PARTY,
}

/** Short-lived data used while starting the game. It is never written to the launcher config. */
class AccountAccessGrant(
    val accountId: AccountId,
    val playerName: String,
    val playerUuid: String,
    private var accessToken: CharArray,
) {
    fun revealAccessToken(): String = accessToken.concatToString()

    fun clear() {
        accessToken.fill('\u0000')
    }

    override fun toString(): String = "AccountAccessGrant(accountId=$accountId, playerName=$playerName)"
}

