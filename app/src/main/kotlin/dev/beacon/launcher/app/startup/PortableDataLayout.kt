package dev.beacon.launcher.app.startup

import dev.beacon.launcher.library.common.path.PathStandards
import java.nio.file.Files
import java.nio.file.LinkOption

object PortableDataLayout {
    fun prepare(options: StartupOptions) {
        val blRoot = PathStandards.normalize(options.dataDirectory)

        Files.createDirectories(options.configDirectory)
        Files.createDirectories(options.configDirectory.resolve("instances"))
        Files.createDirectories(blRoot.resolve("runtime"))
        Files.createDirectories(blRoot.resolve("dependencies"))
        Files.createDirectories(blRoot.resolve("cache/avatars"))
        Files.createDirectories(blRoot.resolve("cache/natives"))
        Files.createDirectories(blRoot.resolve("logs"))
        try {
            Files.setAttribute(blRoot, "dos:hidden", true, LinkOption.NOFOLLOW_LINKS)
        } catch (_: Exception) {
            // Non-Windows development environments do not have DOS attributes.
        }
    }
}

