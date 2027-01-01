package dev.beacon.launcher.app.ui.pages

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.ui.component.BeaconCard
import dev.beacon.launcher.app.ui.design.BeaconColors

@Composable
internal fun PageEmptyState(message: String) {
    BeaconCard(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(16.dp),
    ) {
        Box(
            modifier = Modifier.fillMaxSize(),
            contentAlignment = Alignment.Center,
        ) {
            Text(
                text = message,
                style = androidx.compose.material3.MaterialTheme.typography.bodyMedium,
                color = BeaconColors.TextSecondary,
                modifier = Modifier.padding(16.dp),
            )
        }
    }
}
