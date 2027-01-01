package dev.beacon.launcher.infrastructure.launch

import dev.beacon.launcher.core.domain.launch.GameLaunchException
import dev.beacon.launcher.library.common.path.PathStandards
import java.nio.charset.StandardCharsets
import java.nio.file.Files
import java.nio.file.Path
import java.util.concurrent.TimeUnit

internal data class LocatedJava(
    val executable: Path,
    val majorVersion: Int,
)

internal class JavaRuntimeLocator(
    private val environment: LaunchEnvironment,
) {
    private val versionCache = mutableMapOf<Path, Int?>()

    fun locate(
        customPath: String?,
        requiredMajorVersion: Int,
        minecraftDirectory: Path,
    ): LocatedJava {
        if (!customPath.isNullOrBlank()) {
            val executable = resolveCustomExecutable(customPath, minecraftDirectory)
            val version = probeVersion(executable)
                ?: throw GameLaunchException("无法读取 Java 版本：$executable")
            if (version < requiredMajorVersion) {
                throw GameLaunchException(
                    "所选 Java 为 $version，低于该版本要求的 Java $requiredMajorVersion。",
                )
            }
            return LocatedJava(executable, version)
        }

        val runtimeRoot = minecraftDirectory.resolve("runtime")
        val runtimes = collectExecutables(minecraftDirectory)
            .mapNotNull { executable ->
                probeVersion(executable)?.let { version -> LocatedJava(executable, version) }
            }
            .filter { it.majorVersion >= requiredMajorVersion }
            .sortedWith(
                compareBy<LocatedJava> { if (it.majorVersion == requiredMajorVersion) 0 else 1 }
                    .thenBy { it.majorVersion }
                    .thenBy { if (it.executable.startsWith(runtimeRoot)) 0 else 1 }
                    .thenBy { it.executable.toString().lowercase() },
            )

        return runtimes.firstOrNull()
            ?: throw GameLaunchException(
                "未找到 Java $requiredMajorVersion 或更高版本。请在设置中指定 Java 路径，或先安装所需的 Java。",
            )
    }

    private fun collectExecutables(minecraftDirectory: Path): List<Path> {
        val candidates = linkedSetOf<Path>()
        findExecutableInHome(environment.javaHome?.let(Path::of))?.let(candidates::add)
        for (variable in listOf("BEACON_JAVA_HOME", "JAVA_HOME")) {
            environmentValue(variable)?.let(Path::of)
                ?.let(::findExecutableInHome)
                ?.let(candidates::add)
        }

        val runtimeRoot = minecraftDirectory.resolve("runtime")
        if (Files.isDirectory(runtimeRoot)) {
            Files.walk(runtimeRoot, 6).use { paths ->
                paths.filter { path -> Files.isRegularFile(path) && isJavaExecutable(path) }
                    .map(::preferWindowlessExecutable)
                    .forEach(candidates::add)
            }
        }

        environmentValue("PATH")
            ?.split(environment.pathSeparator)
            ?.map(String::trim)
            ?.filter(String::isNotEmpty)
            ?.forEach { entry ->
                val directory = Path.of(entry)
                executableNames()
                    .map(directory::resolve)
                    .firstOrNull(Files::isRegularFile)
                    ?.let(::preferWindowlessExecutable)
                    ?.let(candidates::add)
            }

        val installationRoots = buildList {
            environmentValue("ProgramFiles")?.let(Path::of)?.let { root ->
                addAll(
                    listOf("Java", "Eclipse Adoptium", "Microsoft", "BellSoft", "Zulu", "ZuluCommunity")
                        .map(root::resolve),
                )
            }
            environmentValue("ProgramFiles(x86)")?.let(Path::of)?.let { root ->
                add(root.resolve("Java"))
            }
            environmentValue("USERPROFILE")?.let(Path::of)?.let { home ->
                add(home.resolve(".jdks"))
            }
        }
        for (root in installationRoots) {
            if (!Files.isDirectory(root)) continue
            Files.newDirectoryStream(root).use { directories ->
                for (directory in directories) {
                    if (!Files.isDirectory(directory)) continue
                    findExecutableInHome(directory)?.let(candidates::add)
                }
            }
        }

        return candidates.toList()
    }

    private fun resolveCustomExecutable(rawPath: String, minecraftDirectory: Path): Path {
        val resolved = PathStandards.resolve(rawPath, minecraftDirectory)
        val executable = when {
            Files.isDirectory(resolved) -> findExecutableInHome(resolved)
            Files.isRegularFile(resolved) -> preferWindowlessExecutable(resolved)
            else -> null
        }
        return executable ?: throw GameLaunchException("Java 路径无效或不存在：$resolved")
    }

    private fun findExecutableInHome(home: Path?): Path? {
        if (home == null || !Files.isDirectory(home)) return null
        for (name in executableNames()) {
            for (relative in listOf("bin/$name", name)) {
                val candidate = home.resolve(relative)
                if (Files.isRegularFile(candidate)) return preferWindowlessExecutable(candidate)
            }
        }
        return null
    }

    private fun preferWindowlessExecutable(executable: Path): Path {
        val normalized = PathStandards.normalize(executable)
        if (environment.osName == "windows" && normalized.fileName.toString().equals("java.exe", true)) {
            val windowless = normalized.resolveSibling("javaw.exe")
            if (Files.isRegularFile(windowless)) return PathStandards.normalize(windowless)
        }
        return normalized
    }

    private fun executableNames(): List<String> =
        if (environment.osName == "windows") listOf("javaw.exe", "java.exe") else listOf("java")

    private fun isJavaExecutable(path: Path): Boolean =
        executableNames().any { path.fileName.toString().equals(it, ignoreCase = true) }

    private fun probeVersion(executable: Path): Int? {
        val normalized = PathStandards.normalize(executable)
        if (versionCache.containsKey(normalized)) return versionCache[normalized]
        val probeExecutable = if (
            environment.osName == "windows" &&
            normalized.fileName.toString().equals("javaw.exe", ignoreCase = true)
        ) {
            normalized.resolveSibling("java.exe").takeIf(Files::isRegularFile) ?: normalized
        } else {
            normalized
        }
        val version = runCatching {
            val process = ProcessBuilder(probeExecutable.toString(), "-version")
                .redirectErrorStream(true)
                .start()
            if (!process.waitFor(5, TimeUnit.SECONDS)) {
                process.destroyForcibly()
                return@runCatching null
            }
            val output = process.inputStream.bufferedReader(StandardCharsets.UTF_8).use { it.readText() }
            if (process.exitValue() != 0) return@runCatching null
            parseMajorVersion(output)
        }.getOrNull()
        versionCache[normalized] = version
        return version
    }

    private fun parseMajorVersion(output: String): Int? {
        val version = VERSION_PATTERN.find(output)?.groupValues?.getOrNull(1) ?: return null
        val parts = version.split('.')
        return if (parts.firstOrNull() == "1") {
            parts.getOrNull(1)?.toIntOrNull()
        } else {
            parts.firstOrNull()?.toIntOrNull()
        }
    }

    private fun environmentValue(name: String): String? =
        environment.environment.entries
            .firstOrNull { (key, _) -> key.equals(name, ignoreCase = true) }
            ?.value
            ?.takeIf(String::isNotBlank)

    private companion object {
        val VERSION_PATTERN = Regex("""version\s+"([^"]+)"""")
    }
}
