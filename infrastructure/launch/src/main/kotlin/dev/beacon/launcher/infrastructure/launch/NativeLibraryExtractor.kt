package dev.beacon.launcher.infrastructure.launch

import dev.beacon.launcher.core.domain.launch.GameLaunchException
import dev.beacon.launcher.library.common.path.PathStandards
import java.io.IOException
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.StandardCopyOption
import java.util.Comparator
import java.util.zip.ZipEntry
import java.util.zip.ZipFile

internal object NativeLibraryExtractor {
    private const val COMPLETION_MARKER = ".complete"

    fun instanceDirectory(dataDirectory: Path, instanceFolderName: String): Path =
        PathStandards.normalize(dataDirectory.resolve("cache/natives").resolve(instanceFolderName))

    fun extract(nativeJars: List<Path>, destination: Path, cacheKey: String): Path {
        val nativeDirectory = PathStandards.normalize(destination)
        val marker = nativeDirectory.resolve(COMPLETION_MARKER)
        if (Files.isRegularFile(marker) && runCatching { Files.readString(marker) }.getOrNull() == cacheKey) {
            return nativeDirectory
        }
        clear(nativeDirectory)
        Files.createDirectories(nativeDirectory)
        val javaDirectory = nativeDirectory.resolve("java")
        Files.createDirectories(javaDirectory)
        for (directory in listOf("jna", "lwjgl", "netty")) {
            Files.createDirectories(nativeDirectory.resolve(directory))
        }

        for (jar in nativeJars) {
            try {
                ZipFile(jar.toFile()).use { archive ->
                    val entries = archive.entries()
                    while (entries.hasMoreElements()) {
                        val entry = entries.nextElement()
                        if (entry.isDirectory) continue
                        extractEntry(archive, entry, nativeDirectory, javaDirectory)
                    }
                }
            } catch (cause: Exception) {
                throw GameLaunchException("无法解压本地库：$jar", cause)
            }
        }
        Files.writeString(marker, cacheKey)
        return nativeDirectory
    }

    private fun extractEntry(
        archive: ZipFile,
        entry: ZipEntry,
        destination: Path,
        javaLibraryDirectory: Path,
    ) {
        val normalizedName = entry.name.replace('\\', '/')
        if (normalizedName.startsWith("META-INF/", ignoreCase = true)) return
        val relative = Path.of(normalizedName).normalize()
        if (relative.isAbsolute || relative.startsWith("..") || relative.fileName == null) {
            throw GameLaunchException("本地库包含非法路径：${entry.name}")
        }
        val fileName = relative.fileName.toString()
        val rootTarget = PathStandards.normalize(destination.resolve(fileName))
        val javaTarget = PathStandards.normalize(javaLibraryDirectory.resolve(fileName))
        archive.getInputStream(entry).use { input ->
            Files.copy(input, rootTarget, StandardCopyOption.REPLACE_EXISTING)
        }
        val linked = try {
            Files.createLink(javaTarget, rootTarget)
            true
        } catch (_: UnsupportedOperationException) {
            false
        } catch (_: IOException) {
            false
        }
        if (!linked) {
            archive.getInputStream(entry).use { input ->
                Files.copy(input, javaTarget, StandardCopyOption.REPLACE_EXISTING)
            }
        }
    }

    private fun clear(directory: Path) {
        if (!Files.exists(directory)) return
        Files.walk(directory).use { paths ->
            paths.sorted(Comparator.reverseOrder())
                .filter { it != directory }
                .forEach(Files::deleteIfExists)
        }
        Files.deleteIfExists(directory)
    }
}
