package dev.beacon.launcher.app.runtime

import dev.beacon.launcher.app.config.MicrosoftClientConfiguration
import dev.beacon.launcher.app.config.ContentProviderConfiguration
import dev.beacon.launcher.app.logging.LauncherLog
import dev.beacon.launcher.app.startup.StartupOptions
import dev.beacon.launcher.app.state.AccountController
import dev.beacon.launcher.app.state.CatalogController
import dev.beacon.launcher.app.state.GameLaunchController
import dev.beacon.launcher.app.state.GameLaunchState
import dev.beacon.launcher.app.state.MinecraftController
import dev.beacon.launcher.app.state.MinecraftEnvironmentState
import dev.beacon.launcher.app.window.WindowShellConfigStore
import dev.beacon.launcher.core.domain.launch.LaunchGame
import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.catalog.CatalogInstallTarget
import dev.beacon.launcher.core.model.catalog.CatalogLoader
import dev.beacon.launcher.core.model.config.InstanceSettings
import dev.beacon.launcher.core.model.config.VersionIsolationMode
import dev.beacon.launcher.core.model.launch.GameLaunchOptions
import dev.beacon.launcher.core.model.launch.GameLaunchRequest
import dev.beacon.launcher.core.model.version.VersionSummary
import dev.beacon.launcher.core.model.version.VersionLoader
import dev.beacon.launcher.infrastructure.accounts.DefaultAccountService
import dev.beacon.launcher.infrastructure.catalog.DefaultCatalogService
import dev.beacon.launcher.infrastructure.download.FileDownloadEngine
import dev.beacon.launcher.infrastructure.launch.MinecraftFileCompleter
import dev.beacon.launcher.infrastructure.launch.MinecraftGameLauncher
import dev.beacon.launcher.library.common.path.PathStandards
import java.nio.file.Path
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

internal class LauncherRuntime(
    private val options: StartupOptions,
    val configStore: WindowShellConfigStore,
) : AutoCloseable {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val launcherLog = LauncherLog(dataDirectory().resolve("logs"))
    private val accountService = DefaultAccountService(MicrosoftClientConfiguration.CLIENT_ID)
    private var downloadEngine: FileDownloadEngine? = null
    private var catalogControllerInstance: CatalogController? = null
    private var gameLaunchController: GameLaunchController? = null
    private var gameLaunchCollector: Job? = null
    private val _gameLaunchState = MutableStateFlow<GameLaunchState>(GameLaunchState.Idle)

    val minecraftController = MinecraftController(scope = scope, launcherLog = launcherLog)
    val accountController = AccountController(
        accountService = accountService,
        currentConfig = configStore::currentConfig,
        updateConfig = { updated -> configStore.updateConfig { updated } },
        scope = scope,
        launcherLog = launcherLog,
    )
    val gameLaunchState: StateFlow<GameLaunchState> = _gameLaunchState.asStateFlow()

    val config: StateFlow<dev.beacon.launcher.core.model.config.LauncherConfig?> = configStore.config
    val avatarCacheDirectory: Path = dataDirectory().resolve("cache/avatars")

    fun start() {
        scope.launch {
            launcherLog.info("启动器启动，配置目录 ${options.configDirectory}")
        }
        val config = configStore.currentConfig() ?: return
        minecraftController.scan(
            configuredDirectory = config.game.gameDirectory,
            launcherDirectory = options.launcherDirectory,
        )
    }

    fun selectVersion(version: VersionSummary) {
        configStore.updateConfig { config ->
            config.copy(game = config.game.copy(selectedVersionId = version.folderName))
        }
    }

    fun selectAccount(account: AccountSummary) {
        accountController.selectAccount(account)
    }

    suspend fun resolveAccountSkinUrl(accountId: String): String? {
        val account = configStore.currentConfig()
            ?.accounts
            ?.firstOrNull { it.id.value == accountId }
            ?: return null
        return withContext(Dispatchers.IO) {
            accountService.resolveSkinUrl(account)
        }
    }

    fun updateAccountSkinUrl(accountId: String, skinUrl: String) {
        configStore.updateConfig { config ->
            if (config.accounts.none { it.id.value == accountId && it.skinUrl == null }) {
                return@updateConfig config
            }
            config.copy(
                accounts = config.accounts.map { account ->
                    if (account.id.value == accountId) account.copy(skinUrl = skinUrl) else account
                },
            )
        }
    }

    fun instanceSettings(folderName: String): InstanceSettings =
        (configStore.currentConfig() ?: return InstanceSettings()).game.settingsForInstance(folderName)

    fun updateInstanceSettings(
        folderName: String,
        transform: (InstanceSettings) -> InstanceSettings,
    ) {
        configStore.updateConfig { config ->
            val updated = transform(config.game.settingsForInstance(folderName))
            val overrides = if (updated == config.game.defaultInstanceSettings()) {
                config.game.instances - folderName
            } else {
                config.game.instances + (folderName to updated)
            }
            config.copy(
                game = config.game.copy(
                    instances = overrides,
                ),
            )
        }
    }

    fun launch(version: VersionSummary, account: AccountSummary) {
        val config = configStore.currentConfig() ?: return
        val environment = minecraftController.state.value as? MinecraftEnvironmentState.Ready ?: return
        val settings = config.game.settingsForInstance(version.folderName)
        ensureGameLaunchController().launch(
            GameLaunchRequest(
                versionId = version.id,
                versionFolderName = version.folderName,
                account = account,
                minecraftDirectory = environment.directory,
                dataDirectory = dataDirectory().toString(),
                options = GameLaunchOptions(
                    memoryMegabytes = settings.memoryMegabytes,
                    javaPath = settings.javaPath,
                    versionIsolation = settings.versionIsolation,
                    autoJoinServer = settings.autoJoinServer,
                ),
            ),
        )
    }

    override fun close() {
        gameLaunchCollector?.cancel()
        catalogControllerInstance?.close()
        catalogControllerInstance = null
        downloadEngine?.close()
        scope.cancel()
    }

    fun catalogController(): CatalogController = catalogControllerInstance
        ?: CatalogController(
            service = DefaultCatalogService(
                downloadEngine = ensureDownloadEngine(),
                curseForgeApiKey = ContentProviderConfiguration.CURSEFORGE_API_KEY,
            ),
            scope = scope,
            launcherLog = launcherLog,
            onMinecraftChanged = ::refreshMinecraft,
        ).also { catalogControllerInstance = it }

    fun catalogInstallTarget(
        minecraftDirectory: String,
        selectedVersion: VersionSummary?,
    ): CatalogInstallTarget {
        val settings = selectedVersion
            ?.let { configStore.currentConfig()?.game?.settingsForInstance(it.folderName) }
            ?: configStore.currentConfig()?.game?.defaultInstanceSettings()
            ?: InstanceSettings()
        return CatalogInstallTarget(
            minecraftDirectory = minecraftDirectory,
            dataDirectory = dataDirectory().toString(),
            instanceFolderName = selectedVersion?.folderName.orEmpty(),
            versionIsolationEnabled = settings.versionIsolation == VersionIsolationMode.ENABLED,
            minecraftVersion = selectedVersion?.minecraftVersion
                ?: selectedVersion?.inheritsFrom?.value,
            loaders = selectedVersion?.loaders.orEmpty().mapNotNull { loader ->
                when (loader) {
                    VersionLoader.FORGE -> CatalogLoader.FORGE
                    VersionLoader.NEOFORGE -> CatalogLoader.NEOFORGE
                    VersionLoader.FABRIC -> CatalogLoader.FABRIC
                    VersionLoader.QUILT -> CatalogLoader.QUILT
                    else -> null
                }
            },
        )
    }

    fun refreshMinecraft() {
        val config = configStore.currentConfig() ?: return
        minecraftController.scan(
            configuredDirectory = config.game.gameDirectory,
            launcherDirectory = options.launcherDirectory,
        )
    }

    private fun ensureGameLaunchController(): GameLaunchController {
        gameLaunchController?.let { return it }
        val engine = ensureDownloadEngine()
        val controller = GameLaunchController(
            launchGame = LaunchGame(
                accountService = accountService,
                gameLauncher = MinecraftGameLauncher(),
                fileCompleter = MinecraftFileCompleter(engine),
            ),
            scope = scope,
            launcherLog = launcherLog,
        )
        gameLaunchCollector = scope.launch {
            controller.state.collectLatest { _gameLaunchState.value = it }
        }
        gameLaunchController = controller
        return controller
    }

    private fun dataDirectory(): Path = PathStandards.normalize(options.dataDirectory)

    private fun ensureDownloadEngine(): FileDownloadEngine = downloadEngine
        ?: FileDownloadEngine().also { downloadEngine = it }

}
