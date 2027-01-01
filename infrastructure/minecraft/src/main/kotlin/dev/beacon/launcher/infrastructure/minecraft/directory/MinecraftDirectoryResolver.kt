package dev.beacon.launcher.infrastructure.minecraft.directory

import dev.beacon.launcher.library.common.path.PathStandards
import java.nio.file.Files
import java.nio.file.Path

enum class MinecraftDirectorySource {
    CURRENT_DIRECTORY,
    OFFICIAL_DIRECTORY,
    CONFIGURED_DIRECTORY,
}

data class MinecraftDirectoryLocation(
    val path: Path,
    val source: MinecraftDirectorySource,
    val exists: Boolean,
    val currentDirectory: Path,
    val officialDirectory: Path,
)

/**
 * The current launcher folder is the default Minecraft player directory. It is created on first
 * use. The official launcher folder is exposed as a selectable alternative but is never adopted
 * automatically.
 */
class MinecraftDirectoryResolver(
    private val environment: Map<String, String> = System.getenv(),
    private val operatingSystem: String = System.getProperty("os.name"),
    private val userHome: Path = PathStandards.normalize(Path.of(System.getProperty("user.home"))),
) {
    fun resolve(
        configuredDirectory: String?,
        launcherDirectory: Path,
    ): MinecraftDirectoryLocation {
        val normalizedLauncherDirectory = PathStandards.normalize(launcherDirectory)
        val currentDirectory = PathStandards.normalize(normalizedLauncherDirectory.resolve(".minecraft"))
        val officialDirectory = officialDirectory()

        if (!configuredDirectory.isNullOrBlank()) {
            val configuredPath = PathStandards.resolve(configuredDirectory, normalizedLauncherDirectory)
            return MinecraftDirectoryLocation(
                path = configuredPath,
                source = when (configuredPath) {
                    currentDirectory -> MinecraftDirectorySource.CURRENT_DIRECTORY
                    officialDirectory -> MinecraftDirectorySource.OFFICIAL_DIRECTORY
                    else -> MinecraftDirectorySource.CONFIGURED_DIRECTORY
                },
                exists = Files.isDirectory(configuredPath),
                currentDirectory = currentDirectory,
                officialDirectory = officialDirectory,
            )
        }

        Files.createDirectories(currentDirectory)
        return MinecraftDirectoryLocation(
            path = currentDirectory,
            source = MinecraftDirectorySource.CURRENT_DIRECTORY,
            exists = true,
            currentDirectory = currentDirectory,
            officialDirectory = officialDirectory,
        )
    }

    fun officialDirectory(): Path = when {
        "win" in operatingSystem.lowercase() -> {
            val appData = environment["APPDATA"]?.takeIf(String::isNotBlank)
            val roaming = appData?.let { PathStandards.resolve(it, userHome) }
                ?: PathStandards.normalize(userHome.resolve("AppData/Roaming"))
            roaming.resolve(".minecraft")
        }

        "mac" in operatingSystem.lowercase() -> userHome
            .resolve("Library/Application Support/minecraft")

        else -> userHome.resolve(".minecraft")
    }.let(PathStandards::normalize)
}

