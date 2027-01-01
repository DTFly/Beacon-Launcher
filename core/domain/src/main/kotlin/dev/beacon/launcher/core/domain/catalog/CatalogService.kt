package dev.beacon.launcher.core.domain.catalog

import dev.beacon.launcher.core.model.catalog.CatalogDownloadProgress
import dev.beacon.launcher.core.model.catalog.CatalogDownloadResult
import dev.beacon.launcher.core.model.catalog.CatalogEntry
import dev.beacon.launcher.core.model.catalog.CatalogInstallTarget
import dev.beacon.launcher.core.model.catalog.CatalogQuery
import dev.beacon.launcher.core.model.catalog.CatalogSearchResult

interface CatalogService : AutoCloseable {
    suspend fun search(query: CatalogQuery): CatalogSearchResult

    suspend fun download(
        entry: CatalogEntry,
        target: CatalogInstallTarget,
        onProgress: (CatalogDownloadProgress) -> Unit,
    ): CatalogDownloadResult
}
