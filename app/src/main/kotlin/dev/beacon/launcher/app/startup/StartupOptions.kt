package dev.beacon.launcher.app.startup

import dev.beacon.launcher.library.common.path.PathStandards
import java.nio.file.Path
import java.util.Properties

data class StartupOptions(
    val configDirectory: Path,
    val dataDirectory: Path,
    val launcherDirectory: Path,
)

object StartupOptionsResolver {
    private const val CONFIG_DIRECTORY_ARGUMENT = "--config-dir"
    private const val LEGACY_CONFIG_ARGUMENT = "--config"
    private const val LAUNCHER_DIR_ARGUMENT = "--launcher-dir"
    private const val CONFIG_DIRECTORY_ENV = "BEACON_CONFIG_DIR"
    private const val LEGACY_CONFIG_ENV = "BEACON_CONFIG_FILE"
    private const val CONFIG_DIRECTORY_PROPERTY = "beacon.config.dir"
    private const val LEGACY_CONFIG_PROPERTY = "beacon.config"
    private val DEFAULT_CONFIG_DIRECTORY = Path.of(".bl", "config")

    fun resolve(
        args: Array<String>,
        environment: Map<String, String> = System.getenv(),
        properties: Properties = System.getProperties(),
        workingDirectory: Path = PathStandards.normalize(Path.of("")),
    ): StartupOptions {
        val launcherDirectory = argumentValue(args, LAUNCHER_DIR_ARGUMENT)?.let {
            PathStandards.resolve(it, workingDirectory)
        } ?: PathStandards.normalize(workingDirectory)

        val explicitConfigDirectory = argumentValue(args, CONFIG_DIRECTORY_ARGUMENT)?.let(Path::of)
            ?: environment[CONFIG_DIRECTORY_ENV]?.takeIf(String::isNotBlank)?.let(Path::of)
            ?: properties.getProperty(CONFIG_DIRECTORY_PROPERTY)?.takeIf(String::isNotBlank)?.let(Path::of)
        val legacyConfigPath = argumentValue(args, LEGACY_CONFIG_ARGUMENT)?.let(Path::of)
            ?: environment[LEGACY_CONFIG_ENV]?.takeIf(String::isNotBlank)?.let(Path::of)
            ?: properties.getProperty(LEGACY_CONFIG_PROPERTY)?.takeIf(String::isNotBlank)?.let(Path::of)
        val configDirectory = when {
            explicitConfigDirectory != null -> PathStandards.resolve(explicitConfigDirectory, workingDirectory)
            legacyConfigPath != null -> {
                val resolved = PathStandards.resolve(legacyConfigPath, workingDirectory)
                if (resolved.fileName.toString().endsWith(".json", ignoreCase = true)) {
                    resolved.parent ?: resolved
                } else {
                    resolved
                }
            }
            else -> {
                PathStandards.normalize(launcherDirectory.resolve(DEFAULT_CONFIG_DIRECTORY))
            }
        }
        val portableRoot = PathStandards.normalize(launcherDirectory.resolve(".bl"))
        val dataDirectory = if (PathStandards.normalize(configDirectory).startsWith(portableRoot)) {
            PathStandards.normalize(configDirectory.parent ?: portableRoot)
        } else {
            portableRoot
        }

        return StartupOptions(
            configDirectory = PathStandards.normalize(configDirectory),
            dataDirectory = dataDirectory,
            launcherDirectory = PathStandards.normalize(launcherDirectory),
        )
    }

    private fun argumentValue(args: Array<String>, name: String): String? {
        val prefix = "$name="
        var index = 0
        while (index < args.size) {
            val argument = args[index]
            if (argument == name) {
                val value = args.getOrNull(index + 1)
                    ?: error("$name requires a value")
                require(value.isNotBlank()) { "$name requires a value" }
                return value
            }
            if (argument.startsWith(prefix)) {
                val value = argument.removePrefix(prefix)
                require(value.isNotBlank()) { "$name requires a value" }
                return value
            }
            index += 1
        }
        return null
    }
}

