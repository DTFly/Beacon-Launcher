package dev.beacon.launcher.app.state

import dev.beacon.launcher.app.logging.LauncherLog
import dev.beacon.launcher.core.domain.catalog.CatalogService
import dev.beacon.launcher.core.model.catalog.CatalogDownloadProgress
import dev.beacon.launcher.core.model.catalog.CatalogDownloadResult
import dev.beacon.launcher.core.model.catalog.CatalogEntry
import dev.beacon.launcher.core.model.catalog.CatalogException
import dev.beacon.launcher.core.model.catalog.CatalogInstallTarget
import dev.beacon.launcher.core.model.catalog.CatalogEntryKind
import dev.beacon.launcher.core.model.catalog.CatalogQuery
import dev.beacon.launcher.core.model.catalog.CatalogSearchResult
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

internal data class CatalogSearchState(
    val query: CatalogQuery? = null,
    val loading: Boolean = false,
    val entries: List<CatalogEntry> = emptyList(),
    val notices: List<String> = emptyList(),
    val error: String? = null,
)

internal sealed interface CatalogDownloadState {
    data object Idle : CatalogDownloadState

    data class Running(
        val title: String,
        val progress: CatalogDownloadProgress,
    ) : CatalogDownloadState

    data class Completed(
        val result: CatalogDownloadResult,
    ) : CatalogDownloadState

    data class Failed(
        val title: String,
        val message: String,
    ) : CatalogDownloadState
}

internal class CatalogController(
    private val service: CatalogService,
    private val scope: CoroutineScope,
    private val launcherLog: LauncherLog,
    private val onMinecraftChanged: () -> Unit = {},
) : AutoCloseable {
    private val _searchState = MutableStateFlow(CatalogSearchState())
    private val _downloadState = MutableStateFlow<CatalogDownloadState>(CatalogDownloadState.Idle)
    private var searchJob: Job? = null
    private var downloadJob: Job? = null

    val searchState: StateFlow<CatalogSearchState> = _searchState.asStateFlow()
    val downloadState: StateFlow<CatalogDownloadState> = _downloadState.asStateFlow()

    fun search(query: CatalogQuery) {
        searchJob?.cancel()
        _searchState.value = CatalogSearchState(query = query, loading = true)
        searchJob = scope.launch {
            try {
                val result = service.search(query)
                _searchState.value = CatalogSearchState(
                    query = query,
                    entries = result.entries,
                    notices = result.notices,
                )
                launcherLog.info("目录搜索完成：${query.category}，结果 ${result.entries.size} 个")
            } catch (cause: CancellationException) {
                throw cause
            } catch (cause: CatalogException) {
                _searchState.value = CatalogSearchState(
                    query = query,
                    error = cause.message ?: "目录搜索失败",
                )
            } catch (cause: Exception) {
                launcherLog.warning("目录搜索失败：${query.category}", cause)
                _searchState.value = CatalogSearchState(
                    query = query,
                    error = "无法搜索下载目录：${cause.message ?: "未知错误"}",
                )
            }
        }
    }

    fun download(entry: CatalogEntry, target: CatalogInstallTarget) {
        if (downloadJob?.isActive == true) return
        _downloadState.value = CatalogDownloadState.Running(
            title = entry.title,
            progress = CatalogDownloadProgress(
                phase = dev.beacon.launcher.core.model.catalog.CatalogDownloadPhase.PREPARING,
                currentItem = entry.title,
            ),
        )
        downloadJob = scope.launch {
            try {
                val result = service.download(entry, target) { progress ->
                    _downloadState.value = CatalogDownloadState.Running(entry.title, progress)
                }
                _downloadState.value = CatalogDownloadState.Completed(result)
                if (entry.kind == CatalogEntryKind.GAME_VERSION || entry.kind == CatalogEntryKind.LOADER) {
                    onMinecraftChanged()
                }
                launcherLog.info("目录下载完成：${entry.title} -> ${result.destination}")
            } catch (cause: CancellationException) {
                _downloadState.value = CatalogDownloadState.Idle
                throw cause
            } catch (cause: CatalogException) {
                _downloadState.value = CatalogDownloadState.Failed(entry.title, cause.message ?: "下载失败")
            } catch (cause: Exception) {
                launcherLog.warning("目录下载失败：${entry.title}", cause)
                _downloadState.value = CatalogDownloadState.Failed(
                    entry.title,
                    "无法下载 ${entry.title}：${cause.message ?: "未知错误"}",
                )
            }
        }
    }

    fun cancelDownload() {
        downloadJob?.cancel()
        downloadJob = null
        _downloadState.value = CatalogDownloadState.Idle
    }

    fun clearDownloadFeedback() {
        if (downloadJob?.isActive != true) {
            _downloadState.value = CatalogDownloadState.Idle
        }
    }

    override fun close() {
        searchJob?.cancel()
        downloadJob?.cancel()
        searchJob = null
        downloadJob = null
        service.close()
    }
}
