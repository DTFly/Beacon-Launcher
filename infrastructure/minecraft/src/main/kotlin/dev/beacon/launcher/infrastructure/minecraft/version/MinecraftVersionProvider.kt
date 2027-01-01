package dev.beacon.launcher.infrastructure.minecraft.version

import dev.beacon.launcher.core.domain.version.VersionProvider
import dev.beacon.launcher.core.model.version.ReleaseType
import dev.beacon.launcher.core.model.version.VersionId
import dev.beacon.launcher.core.model.version.VersionLoader
import dev.beacon.launcher.core.model.version.VersionSummary
import java.nio.file.Files
import java.nio.file.Path
import java.util.logging.Level
import java.util.logging.Logger
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

/**
 * Reads standard versions/<folder>/<folder>.json entries and detects loaders from executable
 * metadata: patch records, library coordinates, main classes, argument flags and parent chains.
 * Folder and instance names are never used as loader evidence.
 */
class MinecraftVersionProvider(
    private val minecraftDirectory: Path,
    private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) : VersionProvider {
    private val json = Json {
        ignoreUnknownKeys = true
        isLenient = false
    }

    override suspend fun installedVersions(): List<VersionSummary> = withContext(ioDispatcher) {
        val versionsDirectory = minecraftDirectory.resolve("versions")
        if (!Files.isDirectory(versionsDirectory)) {
            return@withContext emptyList()
        }

        val parsedVersions = mutableListOf<ParsedVersion>()
        Files.newDirectoryStream(versionsDirectory).use { directories ->
            for (directory in directories) {
                if (!Files.isDirectory(directory)) continue
                val versionJson = findVersionJson(directory) ?: continue
                parsedVersions += parseVersion(directory, versionJson) ?: continue
            }
        }

        val versionsByReference = buildMap {
            for (version in parsedVersions) {
                put(version.folderName.lowercase(), version)
                put(version.id.lowercase(), version)
            }
        }
        parsedVersions
            .map { parsed ->
                val resolution = resolveLoaders(
                    version = parsed,
                    versionsByReference = versionsByReference,
                    visiting = linkedSetOf(),
                )
                val loaders = when {
                    resolution.loaders.isNotEmpty() -> resolution.loaders.keys.toList()
                    resolution.isVanilla -> listOf(VersionLoader.VANILLA)
                    else -> listOf(VersionLoader.UNKNOWN)
                }
                val primary = loaders.first()
                VersionEntry(
                    summary = VersionSummary(
                        id = VersionId(parsed.id),
                        displayName = parsed.displayName,
                        releaseType = releaseType(parsed.type),
                        isInstalled = true,
                        folderName = parsed.folderName,
                        loaders = loaders.toCollection(linkedSetOf()),
                        loaderVersion = resolution.loaders[primary],
                        minecraftVersion = resolution.minecraftVersion,
                        inheritsFrom = parsed.inheritsFrom?.let(::VersionId),
                    ),
                    modifiedTime = parsed.modifiedTime,
                )
            }
            .sortedWith { left, right ->
                val byName = left.summary.displayName.compareTo(right.summary.displayName, ignoreCase = true)
                if (byName != 0) {
                    byName
                } else {
                    left.summary.folderName.compareTo(right.summary.folderName, ignoreCase = true)
                }
            }
            .map { it.summary }
    }

    private fun findVersionJson(versionDirectory: Path): Path? {
        val expected = versionDirectory.resolve("${versionDirectory.fileName}.json")
        if (Files.isRegularFile(expected)) {
            return expected
        }

        return Files.newDirectoryStream(versionDirectory, "*.json").use { files ->
            files
                .asSequence()
                .filter { Files.isRegularFile(it) }
                .sortedBy { it.fileName.toString() }
                .firstOrNull()
        }
    }

    private fun parseVersion(versionDirectory: Path, versionJson: Path): ParsedVersion? {
        return try {
            val root = json.parseToJsonElement(Files.readString(versionJson)).jsonObject
            val folderName = versionDirectory.fileName.toString()
            val id = root.stringValue("id")?.takeIf(String::isNotBlank) ?: folderName
            val displayName = root.stringValue("displayName")
                ?.takeIf(String::isNotBlank)
                ?: root.stringValue("name")?.takeIf(String::isNotBlank)
                ?: id
            ParsedVersion(
                folderName = folderName,
                id = id,
                displayName = displayName,
                type = root.stringValue("type"),
                inheritsFrom = root.stringValue("inheritsFrom")?.takeIf(String::isNotBlank),
                mainClass = root.stringValue("mainClass"),
                directLoaders = detectDirectLoaders(root),
                directGameVersion = detectDirectGameVersion(root, id, folderName),
                modifiedTime = Files.getLastModifiedTime(versionDirectory).toMillis(),
            )
        } catch (cause: SerializationException) {
            LOGGER.log(Level.WARNING, "Skipping invalid Minecraft version JSON: $versionJson", cause)
            null
        } catch (cause: IllegalArgumentException) {
            LOGGER.log(Level.WARNING, "Skipping invalid Minecraft version JSON: $versionJson", cause)
            null
        } catch (cause: java.io.IOException) {
            LOGGER.log(Level.WARNING, "Could not read Minecraft version JSON: $versionJson", cause)
            null
        }
    }

    private fun detectDirectLoaders(root: JsonObject): Map<VersionLoader, String?> {
        val detected = linkedMapOf<VersionLoader, String?>()

        fun record(loader: VersionLoader, version: String?) {
            if (loader !in detected || detected[loader] == null) {
                detected[loader] = version?.takeIf(String::isNotBlank)
            }
        }

        val patchElements = (root["patches"] as? JsonArray).orEmpty()
        for (element in patchElements) {
            when (element) {
                is JsonObject -> {
                    val patchId = element.stringValue("id") ?: element.stringValue("name") ?: continue
                    val patchVersion = element.stringValue("version")
                    detectPatchLoader(patchId)?.let { loader -> record(loader, patchVersion) }
                }

                is JsonPrimitive -> {
                    if (element.isString) {
                        detectPatchLoader(element.content)?.let { loader -> record(loader, null) }
                    }
                }

                else -> Unit
            }
        }

        val libraryElements = (root["libraries"] as? JsonArray).orEmpty()
        for (element in libraryElements) {
            val library = element as? JsonObject ?: continue
            val coordinate = library.stringValue("name")
                ?: library.stringValue("coordinates")
                ?: (library["artifact"] as? JsonObject)?.stringValue("name")
                ?: continue
            detectLibraryLoader(coordinate)?.let { loader ->
                record(loader, mavenVersion(coordinate))
            }
        }

        val mainClass = root.stringValue("mainClass")?.lowercase().orEmpty()
        when {
            "net.neoforged." in mainClass -> record(VersionLoader.NEOFORGE, null)
            "net.fabricmc." in mainClass -> record(VersionLoader.FABRIC, null)
            "org.quiltmc." in mainClass -> record(VersionLoader.QUILT, null)
            "top.outlands.foundation." in mainClass -> record(VersionLoader.CLEANROOM, null)
        }

        val argumentText = buildString {
            root["arguments"]?.let(::append)
            append(' ')
            append(root.stringValue("minecraftArguments").orEmpty())
        }
        val normalizedArguments = argumentText.lowercase()
        if ("--fml.neoforgeversion" in normalizedArguments) {
            record(VersionLoader.NEOFORGE, argumentValue(argumentText, "neoForgeVersion"))
        }
        if ("--fml.forgeversion" in normalizedArguments) {
            record(VersionLoader.FORGE, argumentValue(argumentText, "forgeVersion"))
        }

        return detected
    }

    private fun detectDirectGameVersion(
        root: JsonObject,
        id: String,
        folderName: String,
    ): String? {
        val patchGameVersion = (root["patches"] as? JsonArray)
            ?.asSequence()
            ?.filterIsInstance<JsonObject>()
            ?.firstOrNull { element ->
                val patchId = element.stringValue("id") ?: element.stringValue("name")
                patchId.equals("game", ignoreCase = true)
            }
            ?.stringValue("version")
            ?.takeIf(String::isNotBlank)
        if (patchGameVersion != null) return patchGameVersion

        val explicit = listOf("minecraftVersion", "gameVersion", "clientVersion")
            .firstNotNullOfOrNull { key -> root.stringValue(key)?.takeIf(String::isNotBlank) }
        if (explicit != null) return explicit

        val jarVersion = root.stringValue("jar")
            ?.takeIf(::looksLikeGameVersion)
        if (jarVersion != null) return jarVersion

        val inheritedVersion = root.stringValue("inheritsFrom")
            ?.takeIf(::looksLikeGameVersion)
        if (inheritedVersion != null) return inheritedVersion

        return id.takeIf(::looksLikeGameVersion) ?: folderName.takeIf(::looksLikeGameVersion)
    }

    private fun resolveLoaders(
        version: ParsedVersion,
        versionsByReference: Map<String, ParsedVersion>,
        visiting: MutableSet<String>,
    ): LoaderResolution {
        val key = version.folderName.lowercase()
        if (!visiting.add(key)) {
            return LoaderResolution(loaders = emptyMap(), isVanilla = false, minecraftVersion = null)
        }

        try {
            val merged = linkedMapOf<VersionLoader, String?>()
            version.directLoaders.forEach { (loader, loaderVersion) ->
                merged[loader] = loaderVersion
            }

            val parent = version.inheritsFrom?.let { reference ->
                versionsByReference[reference.lowercase()]
            }
            val parentResolution = parent?.let { parsedParent ->
                resolveLoaders(parsedParent, versionsByReference, visiting)
            }
            if (parentResolution != null) {
                parentResolution.loaders.forEach { (loader, loaderVersion) ->
                    if (loader !in merged || merged[loader] == null) {
                        merged[loader] = loaderVersion
                    }
                }
            }

            val ordered = LOADER_PRIORITY.mapNotNull { loader ->
                if (loader in merged) loader to merged[loader] else null
            }.toMap(linkedMapOf())
            val isVanilla = ordered.isEmpty() && (
                version.mainClass.equals(VANILLA_MAIN_CLASS, ignoreCase = true) ||
                    parentResolution?.isVanilla == true
                )
            val minecraftVersion = version.directGameVersion
                ?: parentResolution?.minecraftVersion
                ?: version.inheritsFrom?.takeIf(::looksLikeGameVersion)
                ?: version.id.takeIf { ordered.isEmpty() && looksLikeGameVersion(it) }
                ?: version.folderName.takeIf { ordered.isEmpty() && looksLikeGameVersion(it) }
            return LoaderResolution(
                loaders = ordered,
                isVanilla = isVanilla,
                minecraftVersion = minecraftVersion,
            )
        } finally {
            visiting.remove(key)
        }
    }

    private fun detectPatchLoader(patchId: String): VersionLoader? {
        val normalized = patchId.lowercase().filter(Char::isLetterOrDigit)
        return when {
            "neoforge" in normalized -> VersionLoader.NEOFORGE
            normalized == "forge" || normalized.startsWith("forge") -> VersionLoader.FORGE
            "cleanroom" in normalized -> VersionLoader.CLEANROOM
            "fabric" in normalized -> VersionLoader.FABRIC
            "quilt" in normalized -> VersionLoader.QUILT
            "optifine" in normalized -> VersionLoader.OPTIFINE
            "liteloader" in normalized -> VersionLoader.LITELOADER
            else -> null
        }
    }

    private fun detectLibraryLoader(coordinate: String): VersionLoader? {
        val value = coordinate.lowercase()
        return when {
            value.startsWith("net.neoforged:") || ":neoforge:" in value -> VersionLoader.NEOFORGE
            value.startsWith("net.minecraftforge:forge:") ||
                value.startsWith("net.minecraftforge:fmlloader:") ||
                value.startsWith("net.minecraftforge:fmlearlydisplay:") ||
                value.startsWith("net.minecraftforge:fmlcore:") -> VersionLoader.FORGE
            value.startsWith("com.cleanroommc:") || "cleanroom-loader" in value -> VersionLoader.CLEANROOM
            value.startsWith("net.fabricmc:fabric-loader") -> VersionLoader.FABRIC
            value.startsWith("org.quiltmc:quilt-loader") -> VersionLoader.QUILT
            value.startsWith("optifine:") || "launchwrapper-of" in value -> VersionLoader.OPTIFINE
            value.startsWith("com.mumfrey:liteloader") -> VersionLoader.LITELOADER
            else -> null
        }
    }

    private fun mavenVersion(coordinate: String): String? = coordinate
        .substringBefore('@')
        .split(':')
        .getOrNull(2)
        ?.takeIf(String::isNotBlank)

    private fun argumentValue(argumentText: String, flagName: String): String? {
        val pattern = Regex(
            """--fml\.$flagName["\s,\]]+([^"\s,\]]+)""",
            RegexOption.IGNORE_CASE,
        )
        return pattern.find(argumentText)?.groupValues?.getOrNull(1)
    }

    private fun JsonObject.stringValue(key: String): String? {
        val primitive = this[key] as? JsonPrimitive ?: return null
        return primitive.takeIf { it.isString }?.content
    }

    private fun releaseType(rawType: String?): ReleaseType = when (rawType?.lowercase()) {
        "release" -> ReleaseType.RELEASE
        "snapshot" -> ReleaseType.SNAPSHOT
        "old_beta" -> ReleaseType.OLD_BETA
        "old_alpha" -> ReleaseType.OLD_ALPHA
        else -> ReleaseType.CUSTOM
    }

    private fun looksLikeGameVersion(raw: String): Boolean =
        GAME_VERSION_PATTERN.matches(raw.trim())

    private companion object {
        val LOGGER: Logger = Logger.getLogger(MinecraftVersionProvider::class.java.name)
        const val VANILLA_MAIN_CLASS = "net.minecraft.client.main.Main"
        val GAME_VERSION_PATTERN = Regex(
            """^(?:\d+(?:\.\d+)+(?:[-+][A-Za-z0-9._-]+)?|\d{2,}w\d{2}[a-z](?:[-+].*)?|[a-c]\d\.\d(?:\.\d+)?(?:[a-z])?(?:[-+].*)?|inf-\d{4}|rd-\d{5}|c\d\.\d(?:[a-z])?)(?:[-+][A-Za-z0-9._-]+)?$""",
            RegexOption.IGNORE_CASE,
        )
        val LOADER_PRIORITY = listOf(
            VersionLoader.NEOFORGE,
            VersionLoader.FORGE,
            VersionLoader.CLEANROOM,
            VersionLoader.QUILT,
            VersionLoader.FABRIC,
            VersionLoader.OPTIFINE,
            VersionLoader.LITELOADER,
        )
    }
}

private data class ParsedVersion(
    val folderName: String,
    val id: String,
    val displayName: String,
    val type: String?,
    val inheritsFrom: String?,
    val mainClass: String?,
    val directLoaders: Map<VersionLoader, String?>,
    val directGameVersion: String?,
    val modifiedTime: Long,
)

private data class LoaderResolution(
    val loaders: Map<VersionLoader, String?>,
    val isVanilla: Boolean,
    val minecraftVersion: String?,
)

private data class VersionEntry(
    val summary: VersionSummary,
    val modifiedTime: Long,
)

