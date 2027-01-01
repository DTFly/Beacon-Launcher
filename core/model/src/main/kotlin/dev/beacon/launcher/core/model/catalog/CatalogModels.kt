package dev.beacon.launcher.core.model.catalog

enum class CatalogCategory {
    VANILLA,
    MOD,
    MODPACK,
    RESOURCE_PACK,
    SHADER_PACK,
    DATA_PACK,
    MAP,
}

enum class CatalogSource {
    AUTO,
    MODRINTH,
    CURSEFORGE,
    MCIM,
}

enum class CatalogLoader {
    VANILLA,
    FORGE,
    NEOFORGE,
    FABRIC,
    QUILT,
}

enum class CatalogEntryKind {
    GAME_VERSION,
    LOADER,
    MOD,
    MODPACK,
    RESOURCE_PACK,
    SHADER_PACK,
    DATA_PACK,
    MAP,
}

enum class CatalogOrigin {
    BMCLAPI,
    MOJANG,
    MODRINTH,
    CURSEFORGE,
    MCIM_MODRINTH,
    MCIM_CURSEFORGE,
    FABRIC,
    QUILT,
}

data class CatalogQuery(
    val category: CatalogCategory,
    val source: CatalogSource = CatalogSource.AUTO,
    val text: String = "",
    val minecraftVersion: String? = null,
    val loader: CatalogLoader? = null,
)

data class CatalogEntry(
    val id: String,
    val kind: CatalogEntryKind,
    val origin: CatalogOrigin,
    val title: String,
    val subtitle: String? = null,
    val author: String? = null,
    val iconUrl: String? = null,
    val versionLabel: String? = null,
    val gameVersions: List<String> = emptyList(),
    val loaders: List<CatalogLoader> = emptyList(),
    val downloadCount: Long? = null,
    val updatedAt: String? = null,
)

data class CatalogSearchResult(
    val entries: List<CatalogEntry>,
    val notices: List<String> = emptyList(),
)

data class CatalogInstallTarget(
    val minecraftDirectory: String,
    val dataDirectory: String,
    val instanceFolderName: String,
    val versionIsolationEnabled: Boolean,
    val minecraftVersion: String? = null,
    val loaders: List<CatalogLoader> = emptyList(),
)

enum class CatalogDownloadPhase {
    PREPARING,
    DOWNLOADING,
    EXTRACTING,
    COMPLETED,
}

data class CatalogDownloadProgress(
    val phase: CatalogDownloadPhase,
    val currentItem: String? = null,
    val completedFiles: Int = 0,
    val totalFiles: Int = 0,
    val completedBytes: Long = 0L,
    val totalBytes: Long = 0L,
)

data class CatalogDownloadResult(
    val title: String,
    val destination: String,
    val downloadedFiles: Int,
)

class CatalogException(
    message: String,
    cause: Throwable? = null,
) : RuntimeException(message, cause)
