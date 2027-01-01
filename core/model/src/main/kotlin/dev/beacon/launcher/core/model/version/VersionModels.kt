package dev.beacon.launcher.core.model.version

@JvmInline
value class VersionId(val value: String) {
    init {
        require(value.isNotBlank()) { "Version id must not be blank" }
    }
}

data class VersionSummary(
    val id: VersionId,
    val displayName: String,
    val releaseType: ReleaseType,
    val isInstalled: Boolean,
    val folderName: String = id.value,
    val loaders: Set<VersionLoader> = setOf(VersionLoader.VANILLA),
    val loaderVersion: String? = null,
    val minecraftVersion: String? = null,
    val inheritsFrom: VersionId? = null,
)

enum class VersionLoader {
    VANILLA,
    FORGE,
    NEOFORGE,
    FABRIC,
    QUILT,
    OPTIFINE,
    LITELOADER,
    CLEANROOM,
    UNKNOWN,
}

enum class ReleaseType {
    RELEASE,
    SNAPSHOT,
    OLD_BETA,
    OLD_ALPHA,
    CUSTOM,
}

