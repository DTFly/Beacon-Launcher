package dev.beacon.launcher.app.ui.design

import androidx.compose.material3.lightColorScheme
import androidx.compose.ui.graphics.Color

internal object BeaconColors {
    /** Replaceable application background layer. Cards must never depend on this color. */
    val AppBackground = Color(0xFFF8FAFC)
    /** Opaque surface used only by cards, menus and other elevated containers. */
    val CardSurface = Color(0xFFFFFFFF)
    val TextPrimary = Color(0xFF17212B)
    val TextSecondary = Color(0xFF66717F)
    val Border = Color(0xFFDCE2E9)
    val ControlHover = Color(0x1F212B36)
    val Accent = Color(0xFF2563EB)
    val AccentActive = Color(0xFF1D4ED8)
    val OnAccent = Color(0xFFFFFFFF)
    val CloseHover = Color(0xFFD92D20)

    val MaterialColorScheme = lightColorScheme(
        primary = Accent,
        onPrimary = OnAccent,
        secondary = Accent,
        onSecondary = OnAccent,
        secondaryContainer = CardSurface,
        onSecondaryContainer = TextPrimary,
        tertiary = Accent,
        onTertiary = OnAccent,
        tertiaryContainer = CardSurface,
        onTertiaryContainer = TextPrimary,
        background = AppBackground,
        onBackground = TextPrimary,
        surface = CardSurface,
        onSurface = TextPrimary,
        surfaceVariant = AppBackground,
        onSurfaceVariant = TextSecondary,
        surfaceTint = CardSurface,
        inverseSurface = TextPrimary,
        inverseOnSurface = CardSurface,
        inversePrimary = Accent,
        surfaceContainerLowest = CardSurface,
        surfaceContainerLow = CardSurface,
        surfaceContainer = CardSurface,
        surfaceContainerHigh = CardSurface,
        surfaceContainerHighest = CardSurface,
        outline = Border,
        outlineVariant = Border,
        error = CloseHover,
        onError = OnAccent,
        errorContainer = CardSurface,
        onErrorContainer = CloseHover,
    )
}
