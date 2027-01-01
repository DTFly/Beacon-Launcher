package dev.beacon.launcher.infrastructure.launch

import dev.beacon.launcher.core.domain.launch.GameLaunchException
import dev.beacon.launcher.library.common.path.PathStandards
import java.nio.file.Files
import java.nio.file.Path
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject

internal data class LoadedVersionManifest(
    val id: String,
    val mainClass: String,
    val versionType: String,
    val assetIndexId: String,
    val javaMajorVersion: Int,
    val jvmArguments: List<JsonElement>,
    val gameArguments: List<JsonElement>,
    val legacyMinecraftArguments: String?,
    val libraries: List<JsonObject>,
    val loggingFileId: String?,
    val jarId: String?,
    val clientDownload: RemoteFileArtifact?,
    val clientJarFolder: Path?,
    val assetIndexDownload: RemoteFileArtifact?,
    val loggingDownload: RemoteFileArtifact?,
    val versionFolders: List<Path>,
)

internal data class RemoteFileArtifact(
    val url: String,
    val sha1: String?,
    val size: Long?,
)

internal class MinecraftVersionManifestLoader(
    private val minecraftDirectory: Path,
) {
    private val json = Json {
        ignoreUnknownKeys = true
        isLenient = false
    }
    private val versionsDirectory = minecraftDirectory.resolve("versions")

    fun load(versionFolderName: String): LoadedVersionManifest {
        val requested = versionsDirectory.resolve(versionFolderName)
        val folder = if (Files.isDirectory(requested) && findVersionJson(requested) != null) {
            requested
        } else {
            findVersionFolder(versionFolderName)
                ?: throw GameLaunchException("未找到版本文件夹：$versionFolderName")
        }
        return loadRecursive(PathStandards.normalize(folder), linkedSetOf())
    }

    private fun loadRecursive(
        folder: Path,
        visiting: MutableSet<Path>,
    ): LoadedVersionManifest {
        if (!visiting.add(folder)) {
            throw GameLaunchException("版本继承关系存在循环：${folder.fileName}")
        }
        try {
            val folderName = folder.fileName.toString()
            val document = readDocument(folder)
            val parent = document.stringOrNull("inheritsFrom")?.let { parentId ->
                findVersionFolder(parentId)?.let { loadRecursive(PathStandards.normalize(it), visiting) }
            }
            val arguments = document.objectOrNull("arguments")
            val childJvmArguments = (arguments?.get("jvm") as? JsonArray)?.toList().orEmpty()
            val childGameArguments = (arguments?.get("game") as? JsonArray)?.toList().orEmpty()
            val childLibraries = document.arrayOrNull("libraries")
                ?.mapNotNull { it as? JsonObject }
                .orEmpty()
            val mainClass = document.stringOrNull("mainClass")
                ?: parent?.mainClass
                ?: throw GameLaunchException("版本 $folderName 缺少 mainClass")

            return LoadedVersionManifest(
                id = document.stringOrNull("id") ?: folderName,
                mainClass = mainClass,
                versionType = document.stringOrNull("type") ?: parent?.versionType ?: "release",
                assetIndexId = document.objectOrNull("assetIndex")?.stringOrNull("id")
                    ?: document.stringOrNull("assets")
                    ?: parent?.assetIndexId
                    ?: throw GameLaunchException("版本 $folderName 缺少资源索引信息"),
                javaMajorVersion = document.objectOrNull("javaVersion")?.intOrNull("majorVersion")
                    ?: parent?.javaMajorVersion
                    ?: 8,
                jvmArguments = parent?.jvmArguments.orEmpty() + childJvmArguments,
                gameArguments = parent?.gameArguments.orEmpty() + childGameArguments,
                legacyMinecraftArguments = document.stringOrNull("minecraftArguments")
                    ?: parent?.legacyMinecraftArguments,
                libraries = mergeLibraries(parent?.libraries.orEmpty(), childLibraries),
                loggingFileId = document.objectOrNull("logging")
                    ?.objectOrNull("client")
                    ?.objectOrNull("file")
                    ?.stringOrNull("id")
                    ?: parent?.loggingFileId,
                jarId = document.stringOrNull("jar") ?: parent?.jarId,
                clientDownload = document.objectOrNull("downloads")
                    ?.objectOrNull("client")
                    ?.toRemoteArtifact()
                    ?: parent?.clientDownload,
                clientJarFolder = if (document.objectOrNull("downloads")?.objectOrNull("client") != null) {
                    folder
                } else {
                    parent?.clientJarFolder
                },
                assetIndexDownload = document.objectOrNull("assetIndex")?.toRemoteArtifact()
                    ?: parent?.assetIndexDownload,
                loggingDownload = document.objectOrNull("logging")
                    ?.objectOrNull("client")
                    ?.objectOrNull("file")
                    ?.toRemoteArtifact()
                    ?: parent?.loggingDownload,
                versionFolders = parent?.versionFolders.orEmpty() + folder,
            )
        } finally {
            visiting.remove(folder)
        }
    }

    private fun mergeLibraries(
        parentLibraries: List<JsonObject>,
        childLibraries: List<JsonObject>,
    ): List<JsonObject> {
        val merged = linkedMapOf<String, JsonObject>()
        parentLibraries.forEachIndexed { index, library ->
            merged[libraryKey(library, "parent", index)] = library
        }
        childLibraries.forEachIndexed { index, library ->
            merged[libraryKey(library, "child", index)] = library
        }
        return merged.values.toList()
    }

    private fun libraryKey(library: JsonObject, scope: String, index: Int): String =
        library.stringOrNull("name")
            ?: library.objectOrNull("downloads")
                ?.objectOrNull("artifact")
                ?.stringOrNull("path")
            ?: "$scope:$index"

    private fun findVersionFolder(id: String): Path? {
        val direct = versionsDirectory.resolve(id)
        if (Files.isDirectory(direct) && findVersionJson(direct) != null) return direct
        if (!Files.isDirectory(versionsDirectory)) return null
        Files.newDirectoryStream(versionsDirectory).use { directories ->
            for (directory in directories) {
                if (!Files.isDirectory(directory)) continue
                val document = runCatching { readDocument(directory) }.getOrNull() ?: continue
                if (document.stringOrNull("id") == id) return directory
            }
        }
        return null
    }

    private fun findVersionJson(folder: Path): Path? {
        val preferred = folder.resolve("${folder.fileName}.json")
        if (Files.isRegularFile(preferred)) return preferred
        if (!Files.isDirectory(folder)) return null
        return Files.newDirectoryStream(folder, "*.json").use { stream ->
            stream.firstOrNull { Files.isRegularFile(it) }
        }
    }

    private fun readDocument(folder: Path): JsonObject {
        val file = findVersionJson(folder)
            ?: throw GameLaunchException("版本文件夹 ${folder.fileName} 中没有 JSON 文件")
        val source = try {
            Files.readString(file).removePrefix("\uFEFF")
        } catch (cause: Exception) {
            throw GameLaunchException("无法读取版本 JSON：$file", cause)
        }
        return try {
            json.parseToJsonElement(source) as? JsonObject
                ?: throw GameLaunchException("版本 JSON 不是对象：$file")
        } catch (cause: SerializationException) {
            throw GameLaunchException("版本 JSON 格式无效：$file", cause)
        } catch (cause: IllegalArgumentException) {
            throw GameLaunchException("版本 JSON 格式无效：$file", cause)
        }
    }

    private fun JsonObject.toRemoteArtifact(): RemoteFileArtifact? {
        val url = stringOrNull("url") ?: return null
        return RemoteFileArtifact(
            url = url,
            sha1 = stringOrNull("sha1"),
            size = longOrNull("size"),
        )
    }
}
