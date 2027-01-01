package dev.beacon.launcher.infrastructure.download

import java.nio.file.Path

data class DownloadRequest(
    val destination: Path,
    val sources: List<String>,
    val size: Long? = null,
    val digests: List<FileDigest> = emptyList(),
    val label: String,
    val verifyExisting: Boolean = true,
    val verifyExistingDigest: Boolean = false,
    val allowParallelRanges: Boolean = true,
) {
    init {
        require(label.isNotBlank()) { "下载名称不能为空" }
        require(sources.isNotEmpty() && sources.all(String::isNotBlank)) { "下载源不能为空" }
        require(size == null || size >= 0L) { "文件大小不能为负数" }
        require(digests.map(FileDigest::algorithm).distinct().size == digests.size) {
            "同一摘要算法不能重复"
        }
    }
}
