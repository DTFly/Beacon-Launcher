package dev.beacon.launcher.core.domain.version

import dev.beacon.launcher.core.model.version.VersionSummary

/** Port for local version discovery and metadata sources. */
interface VersionProvider {
    suspend fun installedVersions(): List<VersionSummary>
}

