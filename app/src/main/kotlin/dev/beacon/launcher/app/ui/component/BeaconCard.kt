package dev.beacon.launcher.app.ui.component

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Surface
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconShapes

/** Opaque card container shared by menus, navigation and page content. */
@Composable
internal fun BeaconCard(
    modifier: Modifier = Modifier,
    contentPadding: PaddingValues = PaddingValues(0.dp),
    contentAlignment: Alignment = Alignment.TopStart,
    content: @Composable BoxScope.() -> Unit,
) {
    Surface(
        modifier = modifier,
        shape = BeaconShapes.Rounded,
        color = BeaconColors.CardSurface,
        contentColor = BeaconColors.TextPrimary,
        tonalElevation = 0.dp,
        shadowElevation = 0.dp,
        border = BorderStroke(1.dp, BeaconColors.Border),
    ) {
        Box(
            modifier = Modifier.padding(contentPadding),
            contentAlignment = contentAlignment,
            content = content,
        )
    }
}
