package dev.beacon.launcher.app.ui.pages

import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.ui.component.SectionNavigationCard
import dev.beacon.launcher.app.ui.component.SectionNavigationItem
import dev.beacon.launcher.app.ui.component.BeaconCard
import dev.beacon.launcher.app.ui.component.beaconClickableSurface
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconShapes
import dev.beacon.launcher.core.model.config.InstanceSettings
import dev.beacon.launcher.core.model.config.MAX_MEMORY_MEGABYTES
import dev.beacon.launcher.core.model.config.MIN_MEMORY_MEGABYTES
import dev.beacon.launcher.core.model.config.VersionIsolationMode

private enum class InstanceSettingsSection(
    val label: String,
    val icon: String,
) {
    SETTINGS("设置", "gear.svg"),
    MODIFY("修改", "modify.svg"),
    MODS("Mod管理", "mods.svg"),
    MAPS("地图", "map.svg"),
    SHADERS("光影", "shader.svg"),
    EXPORT("导出", "export.svg"),
}

@Composable
internal fun InstanceSettingsPanel(
    instanceName: String,
    settings: InstanceSettings,
    onSettingsChanged: (InstanceSettings) -> Unit,
) {
    var section by remember(instanceName) { mutableStateOf(InstanceSettingsSection.SETTINGS) }
    val navigationItems = remember {
        InstanceSettingsSection.entries.map { item ->
            SectionNavigationItem(
                value = item,
                label = item.label,
                icon = item.icon,
            )
        }
    }

    Row(
        modifier = Modifier
            .fillMaxSize()
            .padding(vertical = 8.dp),
        verticalAlignment = Alignment.Top,
    ) {
        SectionNavigationCard(
            items = navigationItems,
            selected = section,
            onSelected = { section = it },
        )
        Spacer(modifier = Modifier.width(16.dp))
        BeaconCard(
            modifier = Modifier
                .weight(1f)
                .fillMaxHeight(),
            contentPadding = PaddingValues(16.dp),
        ) {
            if (section == InstanceSettingsSection.SETTINGS) {
                InstanceSettingsContent(
                    instanceName = instanceName,
                    settings = settings,
                    onSettingsChanged = onSettingsChanged,
                )
            }
        }
    }
}

@Composable
private fun InstanceSettingsContent(
    instanceName: String,
    settings: InstanceSettings,
    onSettingsChanged: (InstanceSettings) -> Unit,
) {
    var memoryText by remember(instanceName) {
        mutableStateOf(settings.memoryMegabytes.toString())
    }
    LaunchedEffect(settings.memoryMegabytes) {
        if (memoryText.toIntOrNull() != settings.memoryMegabytes) {
            memoryText = settings.memoryMegabytes.toString()
        }
    }

    Column(modifier = Modifier.width(420.dp)) {
        OutlinedTextField(
            value = memoryText,
            onValueChange = { value ->
                memoryText = value
                value.toIntOrNull()
                    ?.takeIf { it in MIN_MEMORY_MEGABYTES..MAX_MEMORY_MEGABYTES }
                    ?.let { memory ->
                        onSettingsChanged(settings.copy(memoryMegabytes = memory))
                    }
            },
            label = { Text("内存（MB）") },
            singleLine = true,
            shape = BeaconShapes.Rounded,
            modifier = Modifier.width(420.dp),
        )
        Spacer(modifier = Modifier.height(8.dp))
        OutlinedTextField(
            value = settings.javaPath.orEmpty(),
            onValueChange = { value ->
                onSettingsChanged(settings.copy(javaPath = value.ifBlank { null }))
            },
            label = { Text("Java 路径") },
            singleLine = true,
            shape = BeaconShapes.Rounded,
            modifier = Modifier.width(420.dp),
        )
        Spacer(modifier = Modifier.height(8.dp))
        OutlinedTextField(
            value = settings.autoJoinServer.orEmpty(),
            onValueChange = { value ->
                onSettingsChanged(settings.copy(autoJoinServer = value.ifBlank { null }))
            },
            label = { Text("自动进入服务器") },
            singleLine = true,
            shape = BeaconShapes.Rounded,
            modifier = Modifier.width(420.dp),
        )
        Spacer(modifier = Modifier.height(8.dp))
        val isolated = settings.versionIsolation == VersionIsolationMode.ENABLED
        val isolationInteraction = remember { MutableInteractionSource() }
        Row(
            modifier = Modifier
                .width(420.dp)
                .height(44.dp)
                .beaconClickableSurface(
                    interactionSource = isolationInteraction,
                    role = Role.Switch,
                    onClick = {
                        onSettingsChanged(
                            settings.copy(
                                versionIsolation = if (isolated) {
                                    VersionIsolationMode.DISABLED
                                } else {
                                    VersionIsolationMode.ENABLED
                                },
                            ),
                        )
                    },
                )
                .padding(horizontal = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(
                text = "版本隔离",
                style = MaterialTheme.typography.bodyMedium,
                color = BeaconColors.TextPrimary,
                modifier = Modifier.weight(1f),
            )
            Switch(checked = isolated, onCheckedChange = null)
        }
    }
}
