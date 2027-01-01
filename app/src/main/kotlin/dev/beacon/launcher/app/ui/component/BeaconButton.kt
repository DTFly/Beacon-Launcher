package dev.beacon.launcher.app.ui.component

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.border
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconShapes

internal enum class BeaconButtonStyle {
    PRIMARY,
    OUTLINED,
    QUIET,
    DANGER,
}

@Composable
internal fun BeaconButton(
    onClick: () -> Unit,
    style: BeaconButtonStyle,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    contentColor: Color? = null,
    contentPadding: PaddingValues = PaddingValues(horizontal = 12.dp),
    content: @Composable BoxScope.() -> Unit,
) {
    val interactionSource = remember { MutableInteractionSource() }
    val normalBackground = when (style) {
        BeaconButtonStyle.PRIMARY -> if (enabled) BeaconColors.Accent else BeaconColors.Accent.copy(alpha = 0.32f)
        BeaconButtonStyle.OUTLINED, BeaconButtonStyle.QUIET, BeaconButtonStyle.DANGER -> Color.Transparent
    }
    val activeBackground = when (style) {
        BeaconButtonStyle.PRIMARY -> BeaconColors.AccentActive
        BeaconButtonStyle.OUTLINED, BeaconButtonStyle.QUIET, BeaconButtonStyle.DANGER -> BeaconColors.ControlHover
    }
    val foreground = contentColor ?: when (style) {
        BeaconButtonStyle.PRIMARY -> BeaconColors.OnAccent
        BeaconButtonStyle.DANGER -> BeaconColors.CloseHover
        BeaconButtonStyle.OUTLINED, BeaconButtonStyle.QUIET -> BeaconColors.TextPrimary
    }
    var surfaceModifier = modifier
        .defaultMinSize(minHeight = 40.dp)
        .beaconClickableSurface(
            interactionSource = interactionSource,
            normalColor = normalBackground,
            activeColor = activeBackground,
            enabled = enabled,
            onClick = onClick,
        )
    if (style == BeaconButtonStyle.OUTLINED) {
        surfaceModifier = surfaceModifier.border(
            BorderStroke(1.dp, if (enabled) BeaconColors.Border else BeaconColors.Border.copy(alpha = 0.48f)),
            BeaconShapes.Rounded,
        )
    }
    Box(
        modifier = surfaceModifier.padding(contentPadding),
        contentAlignment = Alignment.Center,
    ) {
        androidx.compose.runtime.CompositionLocalProvider(
            androidx.compose.material3.LocalContentColor provides foreground,
        ) {
            content()
        }
    }
}
