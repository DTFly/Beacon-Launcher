package dev.beacon.launcher.app.ui.design

import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable

@Composable
internal fun BeaconTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = BeaconColors.MaterialColorScheme,
        shapes = BeaconShapes.MaterialShapes,
        typography = BeaconTypography.MaterialTypography,
        content = content,
    )
}
