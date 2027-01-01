package dev.beacon.launcher.infrastructure.download

import java.io.IOException
import java.nio.file.Files
import java.nio.file.Path
import java.security.MessageDigest

internal object FileIntegrityVerifier {
    fun isExistingFileSatisfied(request: DownloadRequest): Boolean {
        if (!request.verifyExisting || !Files.isRegularFile(request.destination)) return false
        val actualSize = Files.size(request.destination)
        if (request.size != null && actualSize != request.size) return false
        if (request.size == null && request.digests.isEmpty() && actualSize == 0L) return false
        if (request.verifyExistingDigest && request.digests.isNotEmpty()) {
            return runCatching { matchesDigests(request.destination, request.digests) }
                .getOrDefault(false)
        }
        return true
    }

    fun verifyDownloadedFile(file: Path, request: DownloadRequest) {
        val actualSize = try {
            Files.size(file)
        } catch (cause: IOException) {
            throw DownloadException("无法读取下载文件大小：${request.label}", cause)
        }
        if (request.size != null && actualSize != request.size) {
            throw DownloadException(
                "${request.label} 文件大小不匹配（期望 ${request.size}，实际 $actualSize）",
            )
        }
        if (request.digests.isNotEmpty() && !matchesDigests(file, request.digests)) {
            throw DownloadException("${request.label} 文件校验失败")
        }
    }

    fun matchesDigests(file: Path, digests: List<FileDigest>): Boolean {
        if (digests.isEmpty()) return true
        val actual = computeDigests(file, digests.map(FileDigest::algorithm))
        return digests.all { digest ->
            actual.getValue(digest.algorithm).equals(digest.normalizedExpected, ignoreCase = true)
        }
    }

    private fun computeDigests(
        file: Path,
        algorithms: List<DigestAlgorithm>,
    ): Map<DigestAlgorithm, String> {
        val messageDigests = algorithms.associateWith { algorithm ->
            MessageDigest.getInstance(algorithm.jcaName)
        }
        try {
            Files.newInputStream(file).use { input ->
                val buffer = ByteArray(128 * 1024)
                while (true) {
                    val read = input.read(buffer)
                    if (read < 0) break
                    messageDigests.values.forEach { digest -> digest.update(buffer, 0, read) }
                }
            }
        } catch (cause: IOException) {
            throw DownloadException("无法校验文件：$file", cause)
        }
        return messageDigests.mapValues { (_, digest) ->
            digest.digest().toHex()
        }
    }

    private fun ByteArray.toHex(): String = buildString(size * 2) {
        for (byte in this@toHex) {
            val value = byte.toInt() and 0xFF
            append(HEX[value ushr 4])
            append(HEX[value and 0x0F])
        }
    }

    private const val HEX = "0123456789abcdef"
}
