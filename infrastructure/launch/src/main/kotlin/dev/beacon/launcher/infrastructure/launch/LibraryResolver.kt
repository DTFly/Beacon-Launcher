package dev.beacon.launcher.infrastructure.launch

import dev.beacon.launcher.library.common.path.PathStandards
import java.nio.file.Files
import java.nio.file.Path
import kotlinx.serialization.json.JsonObject

internal data class ResolvedLibraries(
    val classpath: List<Path>,
    val nativeJars: List<Path>,
    val files: List<LibraryFile>,
) {
    companion object {
        val EMPTY = ResolvedLibraries(emptyList(), emptyList(), emptyList())
    }
}

internal data class LibraryFile(
    val path: Path,
    val url: String?,
    val sha1: String?,
    val size: Long?,
    val required: Boolean,
)

internal class LibraryResolver(
    private val environment: LaunchEnvironment,
    private val features: Map<String, Boolean> = emptyMap(),
) {
    fun resolve(libraries: List<JsonObject>, librariesDirectory: Path): ResolvedLibraries {
        val classpath = linkedSetOf<Path>()
        val nativeJars = linkedSetOf<Path>()
        val files = linkedMapOf<Path, LibraryFile>()

        for (library in libraries) {
            if (!library.arrayOrNull("rules").allows(environment, features)) continue
            val name = library.stringOrNull("name")
            val downloads = library.objectOrNull("downloads")
            val artifactObject = downloads?.objectOrNull("artifact")
            val explicitArtifact = artifactObject?.stringOrNull("path")
            val nativeClassifierMap = library.objectOrNull("natives")

            if (nativeClassifierMap != null) {
                explicitArtifact?.let { artifact ->
                    val resolved = resolvePath(librariesDirectory, artifact)
                    files[resolved] = artifactFile(resolved, artifactObject, library).copy(required = false)
                    if (Files.isRegularFile(resolved)) classpath.add(resolved)
                }
                val template = nativeClassifierMap.stringOrNull(environment.osName) ?: continue
                val classifier = expandNativeClassifier(template)
                val classifierObject = downloads?.objectOrNull("classifiers")?.objectOrNull(classifier)
                val classifierPath = classifierObject?.stringOrNull("path")
                if (classifierPath != null) {
                    val resolved = resolvePath(librariesDirectory, classifierPath)
                    files[resolved] = artifactFile(resolved, classifierObject, library)
                    nativeJars.add(resolved)
                }
                continue
            }

            val classifier = mavenClassifier(name)
            if (classifier != null && isNativeClassifier(classifier)) {
                if (!nativeClassifierMatches(classifier)) continue
                val nativePath = explicitArtifact ?: deriveMavenPath(name)
                if (nativePath != null) {
                    val resolved = resolvePath(librariesDirectory, nativePath)
                    files[resolved] = artifactFile(resolved, artifactObject, library, nativePath)
                    nativeJars.add(resolved)
                }
                continue
            }

            val artifactPath = explicitArtifact ?: deriveMavenPath(name)
            if (artifactPath != null) {
                val resolved = resolvePath(librariesDirectory, artifactPath)
                files[resolved] = artifactFile(resolved, artifactObject, library, artifactPath)
                classpath.add(resolved)
            }
        }

        return ResolvedLibraries(classpath.toList(), nativeJars.toList(), files.values.toList())
    }

    private fun resolvePath(librariesDirectory: Path, relative: String): Path =
        PathStandards.normalize(librariesDirectory.resolve(relative))

    private fun expandNativeClassifier(template: String): String {
        val architecture = when (environment.osArch) {
            "x86_64" -> "64"
            "x86" -> "32"
            else -> environment.osArch
        }
        return template.replace("\${arch}", architecture)
    }

    private fun mavenClassifier(name: String?): String? {
        if (name == null) return null
        val parts = name.split(':')
        return parts.getOrNull(3)
    }

    private fun isNativeClassifier(classifier: String): Boolean =
        classifier.startsWith("native-") || classifier.startsWith("natives-")

    private fun nativeClassifierMatches(classifier: String): Boolean {
        val value = classifier.lowercase()
        val osMatches = when (environment.osName) {
            "windows" -> value.contains("windows")
            "osx" -> value.contains("macos") || value.contains("osx")
            "linux" -> value.contains("linux")
            else -> false
        }
        if (!osMatches) return false

        return when {
            value.endsWith("arm64") -> environment.osArch == "arm64"
            value.endsWith("arm32") -> environment.osArch == "arm32"
            value.endsWith("x86_64") || value.endsWith("x64") -> environment.osArch == "x86_64"
            value.endsWith("x86") || value.endsWith("32") -> environment.osArch == "x86"
            else -> environment.osArch in setOf("x86_64", "arm64")
        }
    }

    private fun deriveMavenPath(name: String?): String? {
        val parts = name?.split(':') ?: return null
        if (parts.size < 3) return null
        val group = parts[0].replace('.', '/')
        val artifact = parts[1]
        val version = parts[2]
        val classifier = parts.getOrNull(3)?.let { "-$it" }.orEmpty()
        return "$group/$artifact/$version/$artifact-$version$classifier.jar"
    }

    private fun artifactFile(
        destination: Path,
        artifact: JsonObject?,
        library: JsonObject,
        derivedPath: String? = null,
    ): LibraryFile {
        val url = artifact?.stringOrNull("url")
            ?: derivedPath?.let { path ->
                library.stringOrNull("url")?.trimEnd('/')?.let { base -> "$base/$path" }
            }
        return LibraryFile(
            path = destination,
            url = url,
            sha1 = artifact?.stringOrNull("sha1"),
            size = artifact?.longOrNull("size"),
            required = true,
        )
    }
}
