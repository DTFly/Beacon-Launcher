package dev.beacon.launcher.app.ui

import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.awt.ComposeWindow
import dev.beacon.launcher.app.ui.navigation.AppPage
import dev.beacon.launcher.app.ui.navigation.TopNavigation
import dev.beacon.launcher.app.ui.account.HomeAccountOption
import dev.beacon.launcher.app.runtime.LauncherRuntime
import dev.beacon.launcher.app.state.MinecraftEnvironmentState
import dev.beacon.launcher.app.ui.pages.DownloadsPage
import dev.beacon.launcher.app.ui.pages.HomePage
import dev.beacon.launcher.app.ui.pages.MorePage
import dev.beacon.launcher.app.ui.pages.MultiplayerPage
import dev.beacon.launcher.app.ui.pages.HomeInstanceOption
import dev.beacon.launcher.app.ui.pages.HomePageState
import dev.beacon.launcher.app.ui.pages.SettingsPage
import dev.beacon.launcher.app.window.BeaconWindowShell
import dev.beacon.launcher.core.model.config.InstanceSettings
import dev.beacon.launcher.core.model.version.VersionLoader

@Composable
internal fun BeaconApp(
    window: ComposeWindow,
    runtime: LauncherRuntime,
    onMinimize: () -> Unit,
    onClose: () -> Unit,
) {
    var selectedPage by remember { mutableStateOf(AppPage.MAIN) }
    val config by runtime.config.collectAsState()
    val environment by runtime.minecraftController.state.collectAsState()
    val accountOperation by runtime.accountController.state.collectAsState()
    val gameLaunch by runtime.gameLaunchState.collectAsState()
    val versions = (environment as? MinecraftEnvironmentState.Ready)?.versions.orEmpty()
    val selectedVersion = config?.game?.selectedVersionId?.let { selectedId ->
        versions.firstOrNull { version ->
            version.folderName == selectedId || version.id.value == selectedId
        }
    }
    val selectedAccount = config?.let { current ->
        val selectedId = current.game.selectedAccountId
        current.accounts.firstOrNull { it.id.value == selectedId }
    }

    LaunchedEffect(environment, selectedVersion?.folderName) {
        if (environment is MinecraftEnvironmentState.Ready && selectedVersion == null) {
            versions.firstOrNull()?.let(runtime::selectVersion)
        }
    }
    LaunchedEffect(config?.accounts, selectedAccount?.id) {
        val accounts = config?.accounts.orEmpty()
        if (selectedAccount == null && accounts.isNotEmpty()) {
            runtime.selectAccount(accounts.first())
        }
    }

    BeaconWindowShell(
        window = window,
        onMinimize = onMinimize,
        onClose = onClose,
        navigation = {
            TopNavigation(
                selectedPage = selectedPage,
                onPageSelected = { selectedPage = it },
            )
        },
    ) {
        when (selectedPage) {
            AppPage.MAIN -> HomePage(
                state = HomePageState(
                    instances = versions.map { version ->
                        HomeInstanceOption(
                            id = version.folderName,
                            name = version.displayName,
                            minecraftVersion = version.minecraftVersion.orEmpty(),
                            loader = version.loaders.joinToString(" + ") { it.displayName() },
                            loaderVersion = version.loaderVersion,
                        )
                    },
                    selectedInstanceId = selectedVersion?.folderName,
                    canLaunch = selectedVersion != null && selectedAccount != null,
                    account = selectedAccount?.let { account ->
                        HomeAccountOption(
                            id = account.id.value,
                            displayName = account.displayName,
                            type = account.type,
                            skinUrl = account.skinUrl,
                        )
                    },
                    launchState = gameLaunch,
                ),
                avatarCacheDirectory = runtime.avatarCacheDirectory,
                accounts = config?.accounts.orEmpty(),
                selectedAccountId = selectedAccount?.id?.value,
                accountOperationState = accountOperation,
                instanceSettings = selectedVersion?.let { version ->
                    runtime.instanceSettings(version.folderName)
                } ?: InstanceSettings(),
                resolveSkinUrl = runtime::resolveAccountSkinUrl,
                onSkinResolved = runtime::updateAccountSkinUrl,
                onInstanceSelected = { folderName ->
                    versions.firstOrNull { it.folderName == folderName }?.let(runtime::selectVersion)
                },
                onSelectAccount = runtime::selectAccount,
                onRemoveAccount = runtime.accountController::removeAccount,
                onOfflineLogin = runtime.accountController::loginOffline,
                onMicrosoftLogin = runtime.accountController::beginMicrosoftLogin,
                onCancelMicrosoftLogin = runtime.accountController::cancelLogin,
                onThirdPartyLogin = runtime.accountController::loginThirdParty,
                onInstanceSettingsChanged = { updated ->
                    selectedVersion?.let { version ->
                        runtime.updateInstanceSettings(version.folderName) { updated }
                    }
                },
                onStartGame = {
                    if (selectedVersion != null && selectedAccount != null) {
                        runtime.launch(selectedVersion, selectedAccount)
                    }
                },
            )
            AppPage.DOWNLOADS -> {
                val catalogController = remember(runtime) { runtime.catalogController() }
                val catalogSearch by catalogController.searchState.collectAsState()
                val catalogDownload by catalogController.downloadState.collectAsState()
                DownloadsPage(
                    selectedInstance = selectedVersion,
                    environmentReady = environment is MinecraftEnvironmentState.Ready,
                    searchState = catalogSearch,
                    downloadState = catalogDownload,
                    onSearch = catalogController::search,
                    onDownload = { entry ->
                        val ready = environment as? MinecraftEnvironmentState.Ready
                        if (ready != null) {
                            catalogController.download(
                                entry = entry,
                                target = runtime.catalogInstallTarget(ready.directory, selectedVersion),
                            )
                        }
                    },
                    onCancelDownload = catalogController::cancelDownload,
                    onDismissDownload = catalogController::clearDownloadFeedback,
                )
            }
            AppPage.MULTIPLAYER -> MultiplayerPage()
            AppPage.SETTINGS -> SettingsPage()
            AppPage.MORE -> MorePage()
        }
    }
}

private fun VersionLoader.displayName(): String = when (this) {
    VersionLoader.VANILLA -> "原版"
    VersionLoader.FORGE -> "Forge"
    VersionLoader.NEOFORGE -> "NeoForge"
    VersionLoader.FABRIC -> "Fabric"
    VersionLoader.QUILT -> "Quilt"
    VersionLoader.OPTIFINE -> "OptiFine"
    VersionLoader.LITELOADER -> "LiteLoader"
    VersionLoader.CLEANROOM -> "Cleanroom"
    VersionLoader.UNKNOWN -> "未知"
}
