package dev.beacon.launcher.infrastructure.download

enum class DigestAlgorithm(val jcaName: String, val hexLength: Int) {
    SHA1("SHA-1", 40),
    SHA256("SHA-256", 64),
}

data class FileDigest(
    val algorithm: DigestAlgorithm,
    val expected: String,
) {
    init {
        require(expected.length == algorithm.hexLength && expected.all { it.isHexDigit() }) {
            "${algorithm.name} 摘要长度或字符无效"
        }
    }

    internal val normalizedExpected: String = expected.lowercase()

    private fun Char.isHexDigit(): Boolean = this in '0'..'9' || this in 'a'..'f' || this in 'A'..'F'
}
