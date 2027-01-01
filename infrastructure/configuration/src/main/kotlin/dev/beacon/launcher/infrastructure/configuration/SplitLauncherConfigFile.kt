package dev.beacon.launcher.infrastructure.configuration

import dev.beacon.launcher.core.domain.config.LauncherConfigRepository
import dev.beacon.launcher.core.model.account.AccountType
import dev.beacon.launcher.core.model.config.CURRENT_CONFIG_SCHEMA_VERSION
import dev.beacon.launcher.core.model.config.GameSettings
import dev.beacon.launcher.core.model.config.InstanceSettings
import dev.beacon.launcher.core.model.config.LauncherConfig
import dev.beacon.launcher.core.model.config.MAX_MEMORY_MEGABYTES
import dev.beacon.launcher.core.model.config.MIN_MEMORY_MEGABYTES
import dev.beacon.launcher.core.model.config.MIN_WINDOW_HEIGHT
import dev.beacon.launcher.core.model.config.MIN_WINDOW_WIDTH
import dev.beacon.launcher.library.common.identity.UuidStandards
import dev.beacon.launcher.library.common.path.PathStandards
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.StandardCopyOption
import java.security.MessageDigest
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * Persists launcher, account, global instance and per-instance settings as separate files.
 * An instance has no file while its effective settings are identical to the global defaults.
 */
class SplitLauncherConfigFile(
    configDirectory: Path,
    private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) : LauncherConfigRepository {
    private val configDirectory = PathStandards.normalize(configDirectory)
    private val launcherFile = this.configDirectory.resolve("launcher.json")
    private val accountsFile = this.configDirectory.resolve("accounts.json")
    private val instancesFile = this.configDirectory.resolve("instances.json")
    private val instanceDirectory = this.configDirectory.resolve("instances")
    private val legacyFile = this.configDirectory.resolve("beacon-launcher.json")

    override suspend fun load(): LauncherConfig? = withContext(ioDispatcher) {
        if (Files.isRegularFile(legacyFile)) {
            return@withContext migrateLegacy()
        }
        if (!Files.isRegularFile(launcherFile) &&
            !Files.isRegularFile(accountsFile) &&
            !Files.isRegularFile(instancesFile) &&
            !hasInstanceFiles()
        ) {
            return@withContext null
        }

        val launcher = readDocument(launcherFile, LauncherSettingsDocument())
        validateDocumentSchema(launcherFile, launcher.schemaVersion)
        val accounts = readDocument(accountsFile, AccountsConfigDocument())
        validateDocumentSchema(accountsFile, accounts.schemaVersion)
        val instances = readDocument(instancesFile, InstancesConfigDocument())
        validateDocumentSchema(instancesFile, instances.schemaVersion)
        val defaults = instances.defaults(instancesFile)
        val instanceOverrides = loadInstanceOverrides()
        val config = LauncherConfig(
            schemaVersion = CURRENT_CONFIG_SCHEMA_VERSION,
            appearance = launcher.appearanceSettings(),
            accounts = accounts.toDomain(accountsFile),
            game = GameSettings(
                gameDirectory = instances.gameDirectory,
                knownGameDirectories = instances.knownGameDirectories,
                memoryMegabytes = defaults.memoryMegabytes,
                javaPath = defaults.javaPath,
                versionIsolation = defaults.versionIsolation,
                autoJoinServer = defaults.autoJoinServer,
                instances = instanceOverrides,
                selectedVersionId = launcher.selectedInstanceId,
                selectedAccountId = launcher.selectedAccountId,
            ),
            window = launcher.windowSettings(),
        )
        validate(config)
        config
    }

    override suspend fun save(config: LauncherConfig) {
        validate(config)
        withContext(ioDispatcher) {
            writeSplitFiles(config)
            removeLegacyAfterSuccessfulMigration()
        }
    }

    private fun migrateLegacy(): LauncherConfig {
        val root = JsonConfigFileSupport.readObject(legacyFile)
        val document = JsonConfigFileSupport.decode<LegacyLauncherConfigDocument>(legacyFile, root)
        val config = document.toDomain(legacyFile)
        validate(config)
        writeSplitFiles(config)
        removeLegacyAfterSuccessfulMigration()
        return config
    }

    private fun writeSplitFiles(config: LauncherConfig) {
        writeDocument(launcherFile, LauncherSettingsDocument.fromDomain(config))
        writeDocument(accountsFile, AccountsConfigDocument.fromDomain(config.accounts))
        writeDocument(instancesFile, InstancesConfigDocument.fromDomain(config.game))
        writeInstanceFiles(config)
    }

    private fun writeInstanceFiles(config: LauncherConfig) {
        Files.createDirectories(instanceDirectory)
        val defaults = config.game.defaultInstanceSettings()
        val overrides = config.game.instances.filterValues { settings -> settings != defaults }
        val expectedFiles = overrides.mapValues { (instanceId, settings) ->
            instanceDirectory.resolve(instanceFileName(instanceId)).also { path ->
                writeDocument(path, InstanceConfigDocument.fromDomain(instanceId, settings))
            }
        }.values.toSet()

        Files.newDirectoryStream(instanceDirectory, "*.json").use { files ->
            files.filter(Files::isRegularFile)
                .filterNot(expectedFiles::contains)
                .forEach(Files::deleteIfExists)
        }
    }

    private fun loadInstanceOverrides(): Map<String, InstanceSettings> {
        if (!Files.isDirectory(instanceDirectory)) return emptyMap()
        val loaded = Files.newDirectoryStream(instanceDirectory, "*.json").use { files ->
            files.filter(Files::isRegularFile)
                .sortedBy { it.fileName.toString() }
                .map { path ->
                    val document = readDocument<InstanceConfigDocument?>(path, null)
                        ?: throw InvalidLauncherConfigException(path, "Instance config document is missing.")
                    validateDocumentSchema(path, document.schemaVersion)
                    if (document.instanceId.isBlank()) {
                        throw InvalidLauncherConfigException(path, "Instance id must not be blank.")
                    }
                    document.instanceId to document.toDomain(path)
                }
                .toList()
        }
        val duplicate = loaded.groupingBy { it.first }.eachCount().entries.firstOrNull { it.value > 1 }
        if (duplicate != null) {
            throw InvalidLauncherConfigException(
                instanceDirectory,
                "Duplicate config for instance: ${duplicate.key}",
            )
        }
        return loaded.toMap()
    }

    private fun hasInstanceFiles(): Boolean =
        Files.isDirectory(instanceDirectory) &&
            Files.newDirectoryStream(instanceDirectory, "*.json").use { it.iterator().hasNext() }

    private inline fun <reified T> readDocument(path: Path, default: T): T {
        if (!Files.isRegularFile(path)) return default
        return JsonConfigFileSupport.decode(path, JsonConfigFileSupport.readObject(path))
    }

    private inline fun <reified T> writeDocument(path: Path, document: T) {
        JsonConfigFileSupport.writeAtomically(path, JsonConfigFileSupport.encode(document))
    }

    private fun validateDocumentSchema(path: Path, foundVersion: Int) {
        if (foundVersion != DOCUMENT_SCHEMA_VERSION) {
            throw UnsupportedConfigSchemaException(
                path = path,
                foundVersion = foundVersion,
                supportedVersion = DOCUMENT_SCHEMA_VERSION,
            )
        }
    }

    private fun removeLegacyAfterSuccessfulMigration() {
        if (!Files.isRegularFile(legacyFile)) return
        val archived = legacyFile.resolveSibling("beacon-launcher.json.migrated")
        Files.move(legacyFile, archived, StandardCopyOption.REPLACE_EXISTING)
        Files.deleteIfExists(archived)
    }

    private fun instanceFileName(instanceId: String): String {
        val slug = instanceId.lowercase()
            .replace(Regex("[^a-z0-9_-]+"), "-")
            .trim('-', '_')
            .take(48)
            .ifBlank { "instance" }
        val digest = MessageDigest.getInstance("SHA-256")
            .digest(instanceId.toByteArray(Charsets.UTF_8))
            .take(6)
            .joinToString("") { byte -> (byte.toInt() and 0xFF).toString(16).padStart(2, '0') }
        return "$slug-$digest.json"
    }

    private fun validate(config: LauncherConfig) {
        if (config.schemaVersion != CURRENT_CONFIG_SCHEMA_VERSION) {
            throw UnsupportedConfigSchemaException(
                path = configDirectory,
                foundVersion = config.schemaVersion,
                supportedVersion = CURRENT_CONFIG_SCHEMA_VERSION,
            )
        }
        require(config.game.memoryMegabytes in MIN_MEMORY_MEGABYTES..MAX_MEMORY_MEGABYTES) {
            "Memory must be between $MIN_MEMORY_MEGABYTES and $MAX_MEMORY_MEGABYTES MB"
        }
        require(config.window.width >= MIN_WINDOW_WIDTH) {
            "Window width must be at least $MIN_WINDOW_WIDTH"
        }
        require(config.window.height >= MIN_WINDOW_HEIGHT) {
            "Window height must be at least $MIN_WINDOW_HEIGHT"
        }
        require(config.game.gameDirectory?.isNotBlank() != false) {
            "Game directory must be null or a non-blank path"
        }
        require(config.game.javaPath?.isNotBlank() != false) {
            "Java path must be null or non-blank"
        }
        require(config.game.autoJoinServer?.isNotBlank() != false) {
            "Auto-join server must be null or non-blank"
        }
        require(config.game.knownGameDirectories.all(String::isNotBlank)) {
            "Known game directories must not contain blank paths"
        }
        require(config.game.knownGameDirectories.distinct().size == config.game.knownGameDirectories.size) {
            "Known game directories must be unique"
        }
        require(config.game.instances.keys.all(String::isNotBlank)) {
            "Instance ids must not be blank"
        }
        config.game.instances.forEach { (instanceId, settings) ->
            require(settings.memoryMegabytes in MIN_MEMORY_MEGABYTES..MAX_MEMORY_MEGABYTES) {
                "Instance $instanceId memory must be between $MIN_MEMORY_MEGABYTES and $MAX_MEMORY_MEGABYTES MB"
            }
            require(settings.javaPath?.isNotBlank() != false) {
                "Instance $instanceId Java path must be null or non-blank"
            }
            require(settings.autoJoinServer?.isNotBlank() != false) {
                "Instance $instanceId auto-join server must be null or non-blank"
            }
        }
        require(config.accounts.all { account -> UuidStandards.parse(account.id.value) != null }) {
            "Account ids must be standard UUID strings"
        }
        require(config.accounts.map { it.id }.distinct().size == config.accounts.size) {
            "Account ids must be unique"
        }
        require(config.accounts.all { it.displayName.isNotBlank() }) {
            "Account display names must not be blank"
        }
        require(config.accounts.all { it.skinUrl?.isNotBlank() != false }) {
            "Account skin URL must be null or non-blank"
        }
        require(
            config.accounts
                .filter { it.type == AccountType.THIRD_PARTY }
                .all { !it.authServer.isNullOrBlank() },
        ) {
            "Third-party accounts require an authentication server"
        }
    }
}
