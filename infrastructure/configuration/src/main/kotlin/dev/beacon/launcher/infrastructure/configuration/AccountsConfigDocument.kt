package dev.beacon.launcher.infrastructure.configuration

import dev.beacon.launcher.core.model.account.AccountId
import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.account.AccountType
import dev.beacon.launcher.library.common.identity.UuidStandards
import java.nio.file.Path
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable

@Serializable
internal data class AccountsConfigDocument(
    val schemaVersion: Int = DOCUMENT_SCHEMA_VERSION,
    val accounts: List<AccountDocument> = emptyList(),
) {
    fun toDomain(path: Path): List<AccountSummary> = accounts.map { it.toDomain(path) }

    companion object {
        fun fromDomain(config: List<AccountSummary>): AccountsConfigDocument = AccountsConfigDocument(
            accounts = config.map(AccountDocument::fromDomain),
        )
    }
}

@Serializable
internal data class AccountDocument(
    val id: String,
    val displayName: String,
    val type: AccountTypeDocument,
    val authServer: String? = null,
    val skinUrl: String? = null,
) {
    fun toDomain(path: Path): AccountSummary {
        val normalizedId = UuidStandards.canonicalize(id)
            ?: throw InvalidLauncherConfigException(path, "Account id is not a valid UUID: $id")
        if (displayName.isBlank()) {
            throw InvalidLauncherConfigException(path, "Account displayName must not be blank.")
        }
        if (type == AccountTypeDocument.THIRD_PARTY && authServer.isNullOrBlank()) {
            throw InvalidLauncherConfigException(path, "Third-party account requires authServer.")
        }
        if (skinUrl != null && skinUrl.isBlank()) {
            throw InvalidLauncherConfigException(path, "Account skinUrl must be omitted or non-blank.")
        }
        return AccountSummary(
            id = AccountId(normalizedId),
            displayName = displayName,
            type = type.toDomain(),
            authServer = authServer,
            skinUrl = skinUrl,
        )
    }

    companion object {
        fun fromDomain(account: AccountSummary) = AccountDocument(
            id = account.id.value,
            displayName = account.displayName,
            type = AccountTypeDocument.fromDomain(account.type),
            authServer = account.authServer,
            skinUrl = account.skinUrl,
        )
    }
}

@Serializable
internal enum class AccountTypeDocument {
    @SerialName("microsoft")
    MICROSOFT,

    @SerialName("offline")
    OFFLINE,

    @SerialName("third_party")
    THIRD_PARTY,
    ;

    fun toDomain(): AccountType = when (this) {
        MICROSOFT -> AccountType.MICROSOFT
        OFFLINE -> AccountType.OFFLINE
        THIRD_PARTY -> AccountType.THIRD_PARTY
    }

    companion object {
        fun fromDomain(type: AccountType): AccountTypeDocument = when (type) {
            AccountType.MICROSOFT -> MICROSOFT
            AccountType.OFFLINE -> OFFLINE
            AccountType.THIRD_PARTY -> THIRD_PARTY
        }
    }
}
