package dev.beacon.launcher.infrastructure.accounts

import dev.beacon.launcher.core.domain.account.AccountAuthenticationException
import dev.beacon.launcher.library.common.identity.UuidStandards

internal fun canonicalUuid(raw: String): String =
    UuidStandards.canonicalize(raw)
        ?: throw AccountAuthenticationException("认证服务返回了无效的角色 UUID")
