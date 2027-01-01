package dev.beacon.launcher.infrastructure.download.bootstrap

import dev.beacon.launcher.infrastructure.download.DigestAlgorithm
import dev.beacon.launcher.infrastructure.download.DownloadException
import dev.beacon.launcher.infrastructure.download.FileDigest
import java.nio.file.Files
import java.nio.file.Path

internal data class DependencyEntry(
    val fileName: String,
    val sha256: String,
    val repositoryPath: String,
    val repository: DependencyRepository = DependencyRepository.CENTRAL,
) {
    val digest: FileDigest = FileDigest(DigestAlgorithm.SHA256, sha256)
}

internal enum class DependencyRepository(
    val manifestId: String,
    val mirrors: List<String>,
) {
    CENTRAL(
        manifestId = "central",
        mirrors = listOf(
            "https://maven.aliyun.com/repository/public/",
            "https://repo1.maven.org/maven2/",
            "https://repo.maven.apache.org/maven2/",
        ),
    ),
    GOOGLE(
        manifestId = "google",
        mirrors = listOf(
            "https://maven.aliyun.com/repository/google/",
            "https://dl.google.com/dl/android/maven2/",
        ),
    ),
    ;

    companion object {
        fun fromManifestId(id: String): DependencyRepository =
            entries.firstOrNull { it.manifestId == id }
                ?: throw DownloadException("未知依赖仓库：$id")
    }
}

internal object DependencyManifest {
    fun load(path: Path): List<DependencyEntry> {
        val entries = Files.readAllLines(path)
            .map(String::trim)
            .filter { it.isNotEmpty() && !it.startsWith('#') }
            .map(::parseLine)
        require(entries.map(DependencyEntry::fileName).distinct().size == entries.size) {
            "依赖清单包含重复文件名"
        }
        return entries
    }

    private fun parseLine(line: String): DependencyEntry {
        val fields = line.split('\t')
        if (fields.size !in 3..4 || fields.any(String::isBlank)) {
            throw DownloadException("依赖清单格式无效：$line")
        }
        val fileName = fields[0]
        val sha256 = fields[1]
        val repositoryPath = fields[2]
        val repository = fields.getOrNull(3)?.let(DependencyRepository::fromManifestId)
            ?: DependencyRepository.CENTRAL
        require(Path.of(fileName).fileName.toString() == fileName && fileName !in setOf(".", "..")) {
            "依赖文件名不能包含路径：$fileName"
        }
        val relative = Path.of(repositoryPath).normalize()
        require(!relative.isAbsolute && !relative.startsWith("..") && relative.nameCount > 0) {
            "依赖仓库路径无效：$repositoryPath"
        }
        return DependencyEntry(
            fileName = fileName,
            sha256 = sha256,
            repositoryPath = relative.joinToString("/") { component -> component.toString() },
            repository = repository,
        )
    }
}
