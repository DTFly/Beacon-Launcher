package dev.beacon.launcher.infrastructure.configuration

import java.nio.file.Path

sealed class ConfigFileException(
    val path: Path,
    message: String,
    cause: Throwable? = null,
) : Exception(message, cause)

class InvalidLauncherConfigException(
    path: Path,
    detail: String,
    cause: Throwable? = null,
) : ConfigFileException(path, detail, cause)

class UnsupportedConfigSchemaException(
    path: Path,
    val foundVersion: Int,
    val supportedVersion: Int,
) : ConfigFileException(
    path,
    "Unsupported config schema version $foundVersion; this launcher supports version $supportedVersion.",
)

