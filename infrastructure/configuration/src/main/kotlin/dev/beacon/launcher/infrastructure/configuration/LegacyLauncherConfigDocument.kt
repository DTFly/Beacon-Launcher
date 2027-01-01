package dev.beacon.launcher.infrastructure.configuration

import dev.beacon.launcher.core.model.config.CURRENT_CONFIG_SCHEMA_VERSION
import dev.beacon.launcher.core.model.config.DEFAULT_MEMORY_MEGABYTES
import dev.beacon.launcher.core.model.config.GameSettings
import dev.beacon.launcher.core.model.config.InstanceSettings
import dev.beacon.launcher.core.model.config.LauncherConfig
import java.nio.file.Path
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonElement

@Serializable
internal data class LegacyLauncherConfigDocument(
    val schemaVersion: Int = CURRENT_CONFIG_SCHEMA_VERSION,
    val appearance: AppearanceDocument = AppearanceDocument(),
    val accounts: List<AccountDocument> = emptyList(),
    val game: LegacyGameDocument = LegacyGameDocument(),
    val window: JsonElement? = null,
) {
    fun toDomain(path: Path): LauncherConfig {
        if (schemaVersion !in 1..CURRENT_CONFIG_SCHEMA_VERSION) {
            throw UnsupportedConfigSchemaException(
                path = path,
                foundVersion = schemaVersion,
                supportedVersion = CURRENT_CONFIG_SCHEMA_VERSION,
            )
        }
        val defaults = InstancesConfigDocument(
            gameDirectory = game.gameDirectory,
            knownGameDirectories = game.knownGameDirectories,
            memoryMegabytes = game.memoryMegabytes,
            javaPath = game.javaPath,
            versionIsolation = game.versionIsolation,
            autoJoinServer = game.autoJoinServer,
        ).defaults(path)
        val instances = game.instances.mapValues { (instanceId, settings) ->
            if (instanceId.isBlank()) {
                throw InvalidLauncherConfigException(path, "game.instances must not contain blank ids.")
            }
            settings.toDomain(path, instanceId)
        }
        return LauncherConfig(
            schemaVersion = CURRENT_CONFIG_SCHEMA_VERSION,
            appearance = LauncherSettingsDocument(appearance = appearance).appearanceSettings(),
            accounts = AccountsConfigDocument(accounts = accounts).toDomain(path),
            game = GameSettings(
                gameDirectory = game.gameDirectory,
                knownGameDirectories = game.knownGameDirectories,
                memoryMegabytes = defaults.memoryMegabytes,
                javaPath = defaults.javaPath,
                versionIsolation = defaults.versionIsolation,
                autoJoinServer = defaults.autoJoinServer,
                instances = instances,
                selectedVersionId = game.selectedVersionId,
                selectedAccountId = game.selectedAccountId,
            ),
            window = LauncherSettingsDocument(window = window).windowSettings(),
        )
    }
}

@Serializable
internal data class LegacyGameDocument(
    val gameDirectory: String? = null,
    val knownGameDirectories: List<String> = emptyList(),
    val memoryMegabytes: Int = DEFAULT_MEMORY_MEGABYTES,
    val javaPath: String? = null,
    val versionIsolation: VersionIsolationDocument = VersionIsolationDocument.ENABLED,
    val autoJoinServer: String? = null,
    val instances: Map<String, LegacyInstanceSettingsDocument> = emptyMap(),
    val selectedVersionId: String? = null,
    val selectedAccountId: String? = null,
)

@Serializable
internal data class LegacyInstanceSettingsDocument(
    val memoryMegabytes: Int = DEFAULT_MEMORY_MEGABYTES,
    val javaPath: String? = null,
    val versionIsolation: VersionIsolationDocument = VersionIsolationDocument.ENABLED,
    val autoJoinServer: String? = null,
) {
    fun toDomain(path: Path, instanceId: String): InstanceSettings =
        InstanceConfigDocument(
            instanceId = instanceId,
            memoryMegabytes = memoryMegabytes,
            javaPath = javaPath,
            versionIsolation = versionIsolation,
            autoJoinServer = autoJoinServer,
        ).toDomain(path)
}
