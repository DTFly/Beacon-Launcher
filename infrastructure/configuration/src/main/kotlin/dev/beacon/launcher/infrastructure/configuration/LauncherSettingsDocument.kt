package dev.beacon.launcher.infrastructure.configuration

import dev.beacon.launcher.core.model.config.AppearanceSettings
import dev.beacon.launcher.core.model.config.LauncherConfig
import dev.beacon.launcher.core.model.config.MIN_WINDOW_HEIGHT
import dev.beacon.launcher.core.model.config.MIN_WINDOW_WIDTH
import dev.beacon.launcher.core.model.config.ThemeMode
import dev.beacon.launcher.core.model.config.WindowSettings
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerialName
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.put

internal const val DOCUMENT_SCHEMA_VERSION = 1

@Serializable
internal data class LauncherSettingsDocument(
    val schemaVersion: Int = DOCUMENT_SCHEMA_VERSION,
    val appearance: AppearanceDocument = AppearanceDocument(),
    val window: JsonElement? = null,
    val selectedInstanceId: String? = null,
    val selectedAccountId: String? = null,
) {
    fun appearanceSettings(): AppearanceSettings = AppearanceSettings(theme = appearance.theme.toDomain())

    fun windowSettings(): WindowSettings = parseWindowSettings(window)

    companion object {
        fun fromDomain(config: LauncherConfig): LauncherSettingsDocument = LauncherSettingsDocument(
            appearance = AppearanceDocument(ThemeDocument.fromDomain(config.appearance.theme)),
            window = buildJsonObject {
                put("width", config.window.width)
                put("height", config.window.height)
            },
            selectedInstanceId = config.game.selectedVersionId,
            selectedAccountId = config.game.selectedAccountId,
        )
    }
}

private fun parseWindowSettings(element: JsonElement?): WindowSettings {
    val window = element as? JsonObject ?: return WindowSettings()
    val width = window["width"].numericIntOrNull()
    val height = window["height"].numericIntOrNull()
    if (width == null || height == null || width < MIN_WINDOW_WIDTH || height < MIN_WINDOW_HEIGHT) {
        return WindowSettings()
    }
    return WindowSettings(width = width, height = height)
}

private fun JsonElement?.numericIntOrNull(): Int? {
    val primitive = this as? JsonPrimitive ?: return null
    if (primitive.isString) return null
    return primitive.intOrNull
}

@Serializable
internal data class AppearanceDocument(
    val theme: ThemeDocument = ThemeDocument.SYSTEM,
)

@Serializable
internal enum class ThemeDocument {
    @SerialName("system")
    SYSTEM,

    @SerialName("light")
    LIGHT,

    @SerialName("dark")
    DARK,
    ;

    fun toDomain(): ThemeMode = when (this) {
        SYSTEM -> ThemeMode.SYSTEM
        LIGHT -> ThemeMode.LIGHT
        DARK -> ThemeMode.DARK
    }

    companion object {
        fun fromDomain(mode: ThemeMode): ThemeDocument = when (mode) {
            ThemeMode.SYSTEM -> SYSTEM
            ThemeMode.LIGHT -> LIGHT
            ThemeMode.DARK -> DARK
        }
    }
}
