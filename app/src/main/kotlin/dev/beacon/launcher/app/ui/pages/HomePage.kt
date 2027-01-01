package dev.beacon.launcher.app.ui.pages

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.sp
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.ui.account.AccountArea
import dev.beacon.launcher.app.ui.account.AccountPanel
import dev.beacon.launcher.app.ui.account.HomeAccountOption
import dev.beacon.launcher.app.state.AccountOperationState
import dev.beacon.launcher.app.state.GameLaunchState
import dev.beacon.launcher.app.ui.component.SvgIcon
import dev.beacon.launcher.app.ui.component.BeaconButton
import dev.beacon.launcher.app.ui.component.BeaconButtonStyle
import dev.beacon.launcher.app.ui.component.BeaconCard
import dev.beacon.launcher.app.ui.component.DisclosureIcon
import dev.beacon.launcher.app.ui.component.beaconClickableSurface
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconMetrics
import dev.beacon.launcher.app.ui.design.BeaconShapes
import dev.beacon.launcher.core.domain.account.ThirdPartyLoginRequest
import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.config.InstanceSettings
import java.nio.file.Path

internal data class HomeInstanceOption(
    val id: String,
    val name: String,
    val minecraftVersion: String,
    val loader: String?,
    val loaderVersion: String? = null,
)

internal data class HomePageState(
    val instances: List<HomeInstanceOption> = emptyList(),
    val selectedInstanceId: String? = null,
    val canLaunch: Boolean = false,
    val account: HomeAccountOption? = null,
    val launchState: GameLaunchState = GameLaunchState.Idle,
) {
    val selectedInstance: HomeInstanceOption?
        get() = instances.firstOrNull { it.id == selectedInstanceId }
}

private enum class HomeContentMode {
    HOME,
    ACCOUNT,
    INSTANCE_SETTINGS,
}

@Composable
internal fun HomePage(
    state: HomePageState = HomePageState(),
    avatarCacheDirectory: Path? = null,
    accounts: List<AccountSummary> = emptyList(),
    selectedAccountId: String? = null,
    accountOperationState: AccountOperationState = AccountOperationState(),
    instanceSettings: InstanceSettings = InstanceSettings(),
    resolveSkinUrl: (suspend (String) -> String?)? = null,
    onSkinResolved: (String, String) -> Unit = { _, _ -> },
    onInstanceSelected: (String) -> Unit = {},
    onSelectAccount: (AccountSummary) -> Unit = {},
    onRemoveAccount: (AccountSummary) -> Unit = {},
    onOfflineLogin: (String) -> Unit = {},
    onMicrosoftLogin: () -> Unit = {},
    onCancelMicrosoftLogin: () -> Unit = {},
    onThirdPartyLogin: (ThirdPartyLoginRequest) -> Unit = {},
    onInstanceSettingsChanged: (InstanceSettings) -> Unit = {},
    onStartGame: () -> Unit = {},
) {
    var contentMode by remember { mutableStateOf(HomeContentMode.HOME) }
    val selectedInstance = state.selectedInstance
    LaunchedEffect(accountOperationState.completedLoginType) {
        if (accountOperationState.completedLoginType != null) {
            contentMode = HomeContentMode.HOME
        }
    }
    LaunchedEffect(state.selectedInstance?.id) {
        if (state.selectedInstance == null) {
            if (contentMode == HomeContentMode.INSTANCE_SETTINGS) {
                contentMode = HomeContentMode.HOME
            }
        }
    }

    Box(modifier = Modifier.fillMaxSize()) {
        val centerMessage = when (val launch = state.launchState) {
            GameLaunchState.Idle -> if (state.selectedInstance == null) "未选择实例" else null
            is GameLaunchState.Launching -> launch.message
            is GameLaunchState.Started -> "游戏已启动"
            is GameLaunchState.Failed -> launch.message
        }
        when (contentMode) {
            HomeContentMode.HOME -> {
                if (centerMessage != null) {
                    BeaconCard(
                        modifier = Modifier.align(Alignment.Center),
                        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 12.dp),
                    ) {
                        Text(
                            text = centerMessage,
                            style = MaterialTheme.typography.bodyMedium,
                            color = if (state.launchState is GameLaunchState.Failed) {
                                BeaconColors.CloseHover
                            } else {
                                BeaconColors.TextSecondary
                            },
                        )
                    }
                }
            }

            HomeContentMode.ACCOUNT -> Box(
                modifier = Modifier
                    .fillMaxSize()
                    .padding(bottom = BeaconMetrics.BottomContentInset),
            ) {
                BeaconCard(
                    modifier = Modifier.fillMaxSize(),
                    contentPadding = PaddingValues(16.dp),
                ) {
                    AccountPanel(
                        accounts = accounts,
                        selectedAccountId = selectedAccountId,
                        operationState = accountOperationState,
                        onSelectAccount = onSelectAccount,
                        onRemoveAccount = onRemoveAccount,
                        onOfflineLogin = onOfflineLogin,
                        onMicrosoftLogin = onMicrosoftLogin,
                        onCancelMicrosoftLogin = onCancelMicrosoftLogin,
                        onThirdPartyLogin = onThirdPartyLogin,
                    )
                }
            }

            HomeContentMode.INSTANCE_SETTINGS -> {
                if (selectedInstance != null) {
                    Box(
                        modifier = Modifier
                            .fillMaxSize()
                            .padding(bottom = BeaconMetrics.BottomContentInset),
                    ) {
                        InstanceSettingsPanel(
                            instanceName = selectedInstance.name,
                            settings = instanceSettings,
                            onSettingsChanged = onInstanceSettingsChanged,
                        )
                    }
                }
            }
        }

        BeaconCard(
            modifier = Modifier
                .align(Alignment.BottomCenter)
                .offset(y = BeaconMetrics.BottomCardGap)
                .fillMaxWidth()
                .height(BeaconMetrics.BottomCardHeight),
        ) {
            Row(
                modifier = Modifier
                    .fillMaxSize()
                    .padding(horizontal = 8.dp, vertical = 4.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                AccountArea(
                    account = state.account,
                    avatarCacheDirectory = avatarCacheDirectory,
                    resolveSkinUrl = resolveSkinUrl,
                    onSkinResolved = onSkinResolved,
                    onClick = {
                        contentMode = if (contentMode == HomeContentMode.ACCOUNT) {
                            HomeContentMode.HOME
                        } else {
                            HomeContentMode.ACCOUNT
                        }
                    },
                )
                Spacer(modifier = Modifier.weight(1f))
                InstanceSelector(
                    state = state,
                    onInstanceSelected = onInstanceSelected,
                )
                Spacer(modifier = Modifier.width(BeaconMetrics.ControlSpacing))
                InstanceSettingsButton(
                    enabled = state.selectedInstance != null,
                    onClick = {
                        contentMode = if (contentMode == HomeContentMode.INSTANCE_SETTINGS) {
                            HomeContentMode.HOME
                        } else {
                            HomeContentMode.INSTANCE_SETTINGS
                        }
                    },
                )
                Spacer(modifier = Modifier.width(12.dp))
                BeaconButton(
                    onClick = onStartGame,
                    style = BeaconButtonStyle.PRIMARY,
                    enabled = state.canLaunch &&
                        state.selectedInstance != null &&
                        state.launchState !is GameLaunchState.Launching,
                    modifier = Modifier
                        .width(BeaconMetrics.PrimaryActionWidth)
                        .height(BeaconMetrics.BottomControlHeight),
                    contentPadding = PaddingValues(0.dp),
                ) {
                    Text(
                        text = if (state.launchState is GameLaunchState.Launching) "启动中…" else "开始游戏",
                        style = MaterialTheme.typography.titleMedium.copy(
                            fontSize = 16.sp,
                            fontWeight = FontWeight.SemiBold,
                        ),
                    )
                }
            }
        }
    }
}

@Composable
private fun InstanceSelector(
    state: HomePageState,
    onInstanceSelected: (String) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val interactionSource = remember { MutableInteractionSource() }

    Box {
        Row(
            modifier = Modifier
                .width(BeaconMetrics.InstanceSelectorWidth)
                .height(BeaconMetrics.BottomControlHeight)
                .beaconClickableSurface(
                    interactionSource = interactionSource,
                    normalColor = BeaconColors.CardSurface,
                    activeColor = BeaconColors.ControlHover,
                    onClick = { expanded = !expanded },
                )
                .padding(start = 12.dp, end = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = state.selectedInstance?.name ?: "选择实例",
                    style = MaterialTheme.typography.bodyMedium,
                    color = if (state.selectedInstance == null) {
                        BeaconColors.TextSecondary
                    } else {
                        BeaconColors.TextPrimary
                    },
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                state.selectedInstance?.metadataLine()?.takeIf(String::isNotBlank)?.let { metadata ->
                    Text(
                        text = metadata,
                        style = MaterialTheme.typography.bodySmall,
                        color = BeaconColors.TextSecondary,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
            }
            DisclosureIcon(
                expanded = expanded,
                tint = BeaconColors.TextSecondary,
                modifier = Modifier.size(18.dp),
            )
        }
        DropdownMenu(
            expanded = expanded,
            onDismissRequest = { expanded = false },
            modifier = Modifier.width(280.dp),
            shape = BeaconShapes.Rounded,
            containerColor = BeaconColors.CardSurface,
            tonalElevation = 0.dp,
            shadowElevation = 6.dp,
            border = BorderStroke(1.dp, BeaconColors.Border),
        ) {
            state.instances.forEach { instance ->
                val selected = instance.id == state.selectedInstanceId
                val itemInteraction = remember(instance.id) { MutableInteractionSource() }
                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(58.dp)
                        .beaconClickableSurface(
                            interactionSource = itemInteraction,
                            normalColor = Color.Transparent,
                            activeColor = BeaconColors.ControlHover,
                            onClick = {
                                expanded = false
                                onInstanceSelected(instance.id)
                            },
                        )
                        .padding(horizontal = 12.dp),
                    contentAlignment = Alignment.CenterStart,
                ) {
                    Column {
                        Text(
                            text = instance.name,
                            style = MaterialTheme.typography.bodyMedium,
                            color = if (selected) BeaconColors.Accent else BeaconColors.TextPrimary,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                        instance.metadataLine().takeIf(String::isNotBlank)?.let { metadata ->
                            Text(
                                text = metadata,
                                style = MaterialTheme.typography.bodySmall,
                                color = BeaconColors.TextSecondary,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun InstanceSettingsButton(
    enabled: Boolean,
    onClick: () -> Unit,
) {
    val interactionSource = remember { MutableInteractionSource() }

    Box(
        modifier = Modifier
            .size(BeaconMetrics.BottomControlHeight)
            .beaconClickableSurface(
                interactionSource = interactionSource,
                normalColor = BeaconColors.CardSurface,
                activeColor = BeaconColors.ControlHover,
                enabled = enabled,
                onClick = onClick,
            )
            .semantics { contentDescription = "当前实例设置" },
        contentAlignment = Alignment.Center,
    ) {
        SvgIcon(
            name = "gear.svg",
            tint = if (enabled) BeaconColors.TextPrimary else BeaconColors.TextSecondary.copy(alpha = 0.45f),
            modifier = Modifier.size(20.dp),
        )
    }
}

internal fun HomeInstanceOption.metadataLine(): String = buildList {
    add(minecraftVersion)
    loader?.let { loaderName ->
        val detail = loaderVersion?.takeIf(String::isNotBlank)?.let { version -> "$loaderName $version" }
            ?: loaderName
        add(detail)
    }
}
    .asSequence()
    .map(String::trim)
    .filter(String::isNotEmpty)
    .filterNot { it.equals(name.trim(), ignoreCase = true) }
    .distinctBy { it.lowercase() }
    .joinToString(" · ")
