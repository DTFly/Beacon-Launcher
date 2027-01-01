package dev.beacon.launcher.app.ui.navigation

import androidx.compose.foundation.background
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsHoveredAsState
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.selection.selectable
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.ui.component.SvgIcon
import dev.beacon.launcher.app.ui.component.beaconPressFeedback
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconShapes

@Composable
internal fun TopNavigation(
    selectedPage: AppPage,
    onPageSelected: (AppPage) -> Unit,
    modifier: Modifier = Modifier,
) {
    Row(
        modifier = modifier.height(40.dp),
        horizontalArrangement = Arrangement.spacedBy(4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        AppPage.entries.forEach { page ->
            NavigationButton(
                page = page,
                selected = page == selectedPage,
                onClick = { onPageSelected(page) },
            )
        }
    }
}

@Composable
private fun NavigationButton(
    page: AppPage,
    selected: Boolean,
    onClick: () -> Unit,
) {
    val interactionSource = remember { MutableInteractionSource() }
    val hovered by interactionSource.collectIsHoveredAsState()
    val pressed by interactionSource.collectIsPressedAsState()
    val active = hovered || pressed
    val background = when {
        selected -> BeaconColors.Accent.copy(alpha = 0.10f)
        active -> BeaconColors.ControlHover
        else -> androidx.compose.ui.graphics.Color.Transparent
    }
    val foreground = if (selected) BeaconColors.Accent else BeaconColors.TextSecondary

    Row(
        modifier = Modifier
            .defaultMinSize(minWidth = 68.dp, minHeight = 36.dp)
            .height(36.dp)
            .clip(BeaconShapes.Rounded)
            .background(background, BeaconShapes.Rounded)
            .beaconPressFeedback(interactionSource)
            .selectable(
                selected = selected,
                interactionSource = interactionSource,
                indication = null,
                role = Role.Tab,
                onClick = onClick,
            )
            .padding(horizontal = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.Center,
    ) {
        SvgIcon(
            name = page.icon,
            tint = foreground,
            modifier = Modifier.size(18.dp),
        )
        Spacer(modifier = Modifier.width(6.dp))
        Text(
            text = page.label,
            style = MaterialTheme.typography.labelLarge,
            color = foreground,
            fontWeight = if (selected) FontWeight.Medium else FontWeight.Normal,
        )
    }
}
