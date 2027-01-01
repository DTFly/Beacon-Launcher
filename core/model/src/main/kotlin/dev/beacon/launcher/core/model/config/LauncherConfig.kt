package dev.beacon.launcher.core.model.config

import dev.beacon.launcher.core.model.account.AccountSummary

const val CURRENT_CONFIG_SCHEMA_VERSION: Int = 8

data class LauncherConfig(
    val schemaVersion: Int = CURRENT_CONFIG_SCHEMA_VERSION,
    val appearance: AppearanceSettings = AppearanceSettings(),
    val accounts: List<AccountSummary> = emptyList(),
    val game: GameSettings = GameSettings(),
    val window: WindowSettings = WindowSettings(),
)

data class WindowSettings(
    val width: Int = DEFAULT_WINDOW_WIDTH,
    val height: Int = DEFAULT_WINDOW_HEIGHT,
) {
    init {
        require(width >= MIN_WINDOW_WIDTH) { "Window width must be at least $MIN_WINDOW_WIDTH" }
        require(height >= MIN_WINDOW_HEIGHT) { "Window height must be at least $MIN_WINDOW_HEIGHT" }
    }
}

data class AppearanceSettings(
    val theme: ThemeMode = ThemeMode.SYSTEM,
)

enum class ThemeMode {
    SYSTEM,
    LIGHT,
    DARK,
}

enum class VersionIsolationMode {
    ENABLED,
    DISABLED,
}

data class GameSettings(
    val gameDirectory: String? = null,
    val knownGameDirectories: List<String> = emptyList(),
    val memoryMegabytes: Int = DEFAULT_MEMORY_MEGABYTES,
    val javaPath: String? = null,
    val versionIsolation: VersionIsolationMode = VersionIsolationMode.ENABLED,
    val autoJoinServer: String? = null,
    val instances: Map<String, InstanceSettings> = emptyMap(),
    val selectedVersionId: String? = null,
    val selectedAccountId: String? = null,
) {
    fun defaultInstanceSettings(): InstanceSettings = InstanceSettings(
        memoryMegabytes = memoryMegabytes,
        javaPath = javaPath,
        versionIsolation = versionIsolation,
        autoJoinServer = autoJoinServer,
    )

    fun settingsForInstance(folderName: String?): InstanceSettings =
        folderName?.let(instances::get) ?: defaultInstanceSettings()
}

data class InstanceSettings(
    val memoryMegabytes: Int = DEFAULT_MEMORY_MEGABYTES,
    val javaPath: String? = null,
    val versionIsolation: VersionIsolationMode = VersionIsolationMode.ENABLED,
    val autoJoinServer: String? = null,
)

const val MIN_MEMORY_MEGABYTES: Int = 512
const val MAX_MEMORY_MEGABYTES: Int = 16_384
const val DEFAULT_MEMORY_MEGABYTES: Int = 2_048

const val DEFAULT_WINDOW_WIDTH: Int = 1_200
const val DEFAULT_WINDOW_HEIGHT: Int = 800
const val MIN_WINDOW_WIDTH: Int = 800
const val MIN_WINDOW_HEIGHT: Int = 600

