package dev.beacon.launcher.app.ui.design

import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Shapes
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

internal object BeaconShapes {
    val CORNER_RADIUS: Dp = 10.dp
    val Rounded = RoundedCornerShape(CORNER_RADIUS)

    val MaterialShapes = Shapes(
        extraSmall = Rounded,
        small = Rounded,
        medium = Rounded,
        large = Rounded,
        extraLarge = Rounded,
    )
}
