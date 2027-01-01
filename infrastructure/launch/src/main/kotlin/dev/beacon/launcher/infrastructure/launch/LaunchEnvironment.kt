package dev.beacon.launcher.infrastructure.launch

import java.io.File

internal data class LaunchEnvironment(
    val osName: String,
    val osVersion: String,
    val osArch: String,
    val pathSeparator: String,
    val environment: Map<String, String>,
    val javaHome: String?,
) {
    companion object {
        fun current(): LaunchEnvironment {
            val rawOs = System.getProperty("os.name").orEmpty()
            val rawArch = System.getProperty("os.arch").orEmpty()
            return LaunchEnvironment(
                osName = when {
                    rawOs.startsWith("Windows", ignoreCase = true) -> "windows"
                    rawOs.contains("mac", ignoreCase = true) || rawOs.contains("darwin", ignoreCase = true) -> "osx"
                    else -> "linux"
                },
                osVersion = System.getProperty("os.version").orEmpty(),
                osArch = when (rawArch.lowercase()) {
                    "amd64", "x86_64" -> "x86_64"
                    "x86", "i386", "i686" -> "x86"
                    "aarch64", "arm64" -> "arm64"
                    "arm" -> "arm32"
                    else -> rawArch.lowercase()
                },
                pathSeparator = File.pathSeparator,
                environment = System.getenv(),
                javaHome = System.getProperty("java.home"),
            )
        }
    }
}
