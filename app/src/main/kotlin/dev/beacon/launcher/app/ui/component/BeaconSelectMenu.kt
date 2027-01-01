package dev.beacon.launcher.app.ui.component

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.border
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconMetrics
import dev.beacon.launcher.app.ui.design.BeaconShapes

internal data class BeaconSelectOption<T>(
    val value: T,
    val label: String,
)

@Composable
internal fun <T> BeaconSelectMenu(
    options: List<BeaconSelectOption<T>>,
    selected: T,
    onSelected: (T) -> Unit,
    modifier: Modifier = Modifier,
) {
    var expanded by remember { mutableStateOf(false) }
    val interactionSource = remember { MutableInteractionSource() }
    val selectedLabel = options.firstOrNull { it.value == selected }?.label.orEmpty()
    Box(modifier) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .height(BeaconMetrics.InputHeight)
                .beaconClickableSurface(
                    interactionSource = interactionSource,
                    normalColor = BeaconColors.CardSurface,
                    activeColor = BeaconColors.ControlHover,
                    onClick = { expanded = !expanded },
                )
                .border(BorderStroke(1.dp, BeaconColors.Border), BeaconShapes.Rounded)
                .padding(start = 12.dp, end = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(
                text = selectedLabel,
                style = MaterialTheme.typography.bodySmall,
                color = BeaconColors.TextPrimary,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f),
            )
            DisclosureIcon(
                expanded = expanded,
                tint = BeaconColors.TextSecondary,
                modifier = Modifier.size(16.dp),
            )
        }
        DropdownMenu(
            expanded = expanded,
            onDismissRequest = { expanded = false },
            modifier = Modifier.width(220.dp),
            shape = BeaconShapes.Rounded,
            containerColor = BeaconColors.CardSurface,
            tonalElevation = 0.dp,
            shadowElevation = 6.dp,
            border = BorderStroke(1.dp, BeaconColors.Border),
        ) {
            options.forEach { option ->
                val itemInteraction = remember(option.value) { MutableInteractionSource() }
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(40.dp)
                        .beaconClickableSurface(
                            interactionSource = itemInteraction,
                            normalColor = BeaconColors.CardSurface,
                            activeColor = BeaconColors.ControlHover,
                            onClick = {
                                expanded = false
                                onSelected(option.value)
                            },
                        )
                        .padding(horizontal = 12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = option.label,
                        style = MaterialTheme.typography.bodySmall,
                        color = if (option.value == selected) BeaconColors.Accent else BeaconColors.TextPrimary,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
            }
        }
    }
}
