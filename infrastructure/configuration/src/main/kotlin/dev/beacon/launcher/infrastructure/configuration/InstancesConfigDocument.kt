package dev.beacon.launcher.infrastructure.configuration

import dev.beacon.launcher.core.model.config.DEFAULT_MEMORY_MEGABYTES
import dev.beacon.launcher.core.model.config.GameSettings
import dev.beacon.launcher.core.model.config.InstanceSettings
import dev.beacon.launcher.core.model.config.MAX_MEMORY_MEGABYTES
import dev.beacon.launcher.core.model.config.MIN_MEMORY_MEGABYTES
import dev.beacon.launcher.core.model.config.VersionIsolationMode
import java.nio.file.Path
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable

@Serializable
internal data class InstancesConfigDocument(
    val schemaVersion: Int = DOCUMENT_SCHEMA_VERSION,
    val gameDirectory: String? = null,
    val knownGameDirectories: List<String> = emptyList(),
    val memoryMegabytes: Int = DEFAULT_MEMORY_MEGABYTES,
    val javaPath: String? = null,
    val versionIsolation: VersionIsolationDocument = VersionIsolationDocument.ENABLED,
    val autoJoinServer: String? = null,
) {
    fun defaults(path: Path): InstanceSettings = validateSettings(
        path = path,
        label = "instances",
        memoryMegabytes = memoryMegabytes,
        javaPath = javaPath,
        versionIsolation = versionIsolation,
        autoJoinServer = autoJoinServer,
    )

    companion object {
        fun fromDomain(game: GameSettings): InstancesConfigDocument = InstancesConfigDocument(
            gameDirectory = game.gameDirectory,
            knownGameDirectories = game.knownGameDirectories,
            memoryMegabytes = game.memoryMegabytes,
            javaPath = game.javaPath,
            versionIsolation = VersionIsolationDocument.fromDomain(game.versionIsolation),
            autoJoinServer = game.autoJoinServer,
        )
    }
}

@Serializable
internal data class InstanceConfigDocument(
    val schemaVersion: Int = DOCUMENT_SCHEMA_VERSION,
    val instanceId: String,
    val memoryMegabytes: Int = DEFAULT_MEMORY_MEGABYTES,
    val javaPath: String? = null,
    val versionIsolation: VersionIsolationDocument = VersionIsolationDocument.ENABLED,
    val autoJoinServer: String? = null,
) {
    fun toDomain(path: Path): InstanceSettings = validateSettings(
        path = path,
        label = "instance $instanceId",
        memoryMegabytes = memoryMegabytes,
        javaPath = javaPath,
        versionIsolation = versionIsolation,
        autoJoinServer = autoJoinServer,
    )

    companion object {
        fun fromDomain(instanceId: String, settings: InstanceSettings) = InstanceConfigDocument(
            instanceId = instanceId,
            memoryMegabytes = settings.memoryMegabytes,
            javaPath = settings.javaPath,
            versionIsolation = VersionIsolationDocument.fromDomain(settings.versionIsolation),
            autoJoinServer = settings.autoJoinServer,
        )
    }
}

private fun validateSettings(
    path: Path,
    label: String,
    memoryMegabytes: Int,
    javaPath: String?,
    versionIsolation: VersionIsolationDocument,
    autoJoinServer: String?,
): InstanceSettings {
    if (memoryMegabytes !in MIN_MEMORY_MEGABYTES..MAX_MEMORY_MEGABYTES) {
        throw InvalidLauncherConfigException(
            path,
            "$label memoryMegabytes must be between $MIN_MEMORY_MEGABYTES and $MAX_MEMORY_MEGABYTES.",
        )
    }
    if (javaPath != null && javaPath.isBlank()) {
        throw InvalidLauncherConfigException(path, "$label javaPath must be omitted or non-blank.")
    }
    if (autoJoinServer != null && autoJoinServer.isBlank()) {
        throw InvalidLauncherConfigException(path, "$label autoJoinServer must be omitted or non-blank.")
    }
    return InstanceSettings(
        memoryMegabytes = memoryMegabytes,
        javaPath = javaPath,
        versionIsolation = versionIsolation.toDomain(),
        autoJoinServer = autoJoinServer,
    )
}

@Serializable
internal enum class VersionIsolationDocument {
    @SerialName("auto")
    AUTO_LEGACY,

    @SerialName("enabled")
    ENABLED,

    @SerialName("disabled")
    DISABLED,
    ;

    fun toDomain(): VersionIsolationMode = when (this) {
        AUTO_LEGACY, ENABLED -> VersionIsolationMode.ENABLED
        DISABLED -> VersionIsolationMode.DISABLED
    }

    companion object {
        fun fromDomain(mode: VersionIsolationMode): VersionIsolationDocument = when (mode) {
            VersionIsolationMode.ENABLED -> ENABLED
            VersionIsolationMode.DISABLED -> DISABLED
        }
    }
}
