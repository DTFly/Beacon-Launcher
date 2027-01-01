package dev.beacon.launcher.app.ui.component

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsHoveredAsState
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.tween
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconMotion
import dev.beacon.launcher.app.ui.design.BeaconShapes

@Composable
internal fun Modifier.beaconClickableSurface(
    interactionSource: MutableInteractionSource,
    normalColor: Color = Color.Transparent,
    activeColor: Color = BeaconColors.ControlHover,
    enabled: Boolean = true,
    role: Role? = Role.Button,
    shape: Shape = BeaconShapes.Rounded,
    onClick: () -> Unit,
): Modifier {
    val hovered by interactionSource.collectIsHoveredAsState()
    val pressed by interactionSource.collectIsPressedAsState()
    val active = enabled && (hovered || pressed)
    return clip(shape)
        .background(if (active) activeColor else normalColor, shape)
        .beaconPressOffset(pressed = pressed, enabled = enabled)
        .clickable(
            enabled = enabled,
            interactionSource = interactionSource,
            indication = null,
            role = role,
            onClick = onClick,
        )
}

@Composable
internal fun Modifier.beaconPressFeedback(
    interactionSource: MutableInteractionSource,
    enabled: Boolean = true,
): Modifier {
    val pressed by interactionSource.collectIsPressedAsState()
    return beaconPressOffset(pressed = pressed, enabled = enabled)
}

@Composable
private fun Modifier.beaconPressOffset(pressed: Boolean, enabled: Boolean): Modifier {
    val offset by animateDpAsState(
        targetValue = if (enabled && pressed) {
            BeaconMotion.PRESS_TRANSLATION_DP.dp
        } else {
            0.dp
        },
        animationSpec = tween(
            durationMillis = BeaconMotion.PRESS_DURATION_MILLIS,
            easing = FastOutSlowInEasing,
        ),
        label = "beacon-press-offset",
    )
    return graphicsLayer { translationY = offset.toPx() }
}
