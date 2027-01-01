package dev.beacon.launcher.app.ui.component

import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import dev.beacon.launcher.app.ui.design.BeaconMotion

/** Shared 0°/180° disclosure rotation used by every expand/collapse control. */
@Composable
internal fun DisclosureIcon(
    expanded: Boolean,
    tint: Color,
    modifier: Modifier = Modifier,
    iconName: String = "chevron-down.svg",
    contentDescription: String? = null,
) {
    val rotation by animateFloatAsState(
        targetValue = if (expanded) 180f else 0f,
        animationSpec = tween(
            durationMillis = BeaconMotion.DISCLOSURE_DURATION_MILLIS,
            easing = FastOutSlowInEasing,
        ),
        label = "disclosure-icon-rotation",
    )
    SvgIcon(
        name = iconName,
        tint = tint,
        contentDescription = contentDescription,
        modifier = modifier.graphicsLayer { rotationZ = rotation },
    )
}
