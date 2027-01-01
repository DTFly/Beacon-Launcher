package dev.beacon.launcher.app.ui.component

import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.ui.design.BeaconColors

internal data class SectionNavigationItem<T>(
    val value: T,
    val label: String,
    val icon: String,
    val dividerBefore: Boolean = false,
)

@Composable
internal fun <T> SectionNavigationCard(
    items: List<SectionNavigationItem<T>>,
    selected: T,
    onSelected: (T) -> Unit,
    modifier: Modifier = Modifier,
) {
    BeaconCard(
        modifier = modifier
            .width(184.dp)
            .fillMaxHeight(),
    ) {
        Column(
            modifier = Modifier.padding(8.dp),
        ) {
            items.forEach { item ->
                if (item.dividerBefore) {
                    Box(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(vertical = 6.dp),
                        contentAlignment = Alignment.Center,
                    ) {
                        Box(
                            modifier = Modifier
                                .fillMaxWidth()
                                .height(1.dp)
                                .background(BeaconColors.Border),
                        )
                    }
                }
                val selectedItem = item.value == selected
                val interactionSource = remember(item.value) { MutableInteractionSource() }
                val selectedColor = BeaconColors.Accent.copy(alpha = 0.10f)
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(44.dp)
                        .beaconClickableSurface(
                            interactionSource = interactionSource,
                            normalColor = if (selectedItem) selectedColor else Color.Transparent,
                            activeColor = if (selectedItem) selectedColor else BeaconColors.ControlHover,
                            onClick = { onSelected(item.value) },
                        )
                        .padding(horizontal = 10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    SvgIcon(
                        name = item.icon,
                        tint = if (selectedItem) BeaconColors.Accent else BeaconColors.TextSecondary,
                        modifier = Modifier.size(18.dp),
                    )
                    Spacer(modifier = Modifier.width(10.dp))
                    Text(
                        text = item.label,
                        style = MaterialTheme.typography.bodyMedium,
                        color = if (selectedItem) BeaconColors.Accent else BeaconColors.TextPrimary,
                        fontWeight = if (selectedItem) FontWeight.Medium else FontWeight.Normal,
                        maxLines = 1,
                    )
                }
            }
        }
    }
}
