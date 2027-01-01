package dev.beacon.launcher.infrastructure.download.bootstrap

import com.sun.net.httpserver.HttpServer
import dev.beacon.launcher.infrastructure.download.DownloadEngineOptions
import java.net.InetSocketAddress
import java.nio.file.Files
import java.nio.file.Path
import java.security.MessageDigest
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger
import org.junit.jupiter.api.Assertions.assertArrayEquals
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

class DependencyBootstrapDownloaderTest {
    @TempDir
    lateinit var temporaryDirectory: Path

    @Test
    fun `downloads dependencies concurrently and reuses verified files without duplicate copies`() {
        val payloads = mapOf(
            "alpha.jar" to "alpha-content".repeat(2_000).toByteArray(),
            "beta.jar" to "beta-content".repeat(2_000).toByteArray(),
        )
        val requestCount = AtomicInteger(0)
        val active = AtomicInteger(0)
        val maximumActive = AtomicInteger(0)
        val executor = Executors.newFixedThreadPool(6)
        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        server.executor = executor
        server.createContext("/repo/") { exchange ->
            val name = exchange.requestURI.path.substringAfterLast('/')
            val bytes = payloads[name] ?: run {
                exchange.sendResponseHeaders(404, -1)
                exchange.close()
                return@createContext
            }
            requestCount.incrementAndGet()
            val nowActive = active.incrementAndGet()
            maximumActive.accumulateAndGet(nowActive) { left, right -> maxOf(left, right) }
            try {
                Thread.sleep(120)
                exchange.sendResponseHeaders(200, bytes.size.toLong())
                exchange.responseBody.use { it.write(bytes) }
            } finally {
                active.decrementAndGet()
            }
        }
        server.start()
        try {
            val manifest = temporaryDirectory.resolve("dependencies.tsv")
            Files.write(
                manifest,
                payloads.map { (name, bytes) -> "$name\t${sha256(bytes)}\tcom/example/$name" },
            )
            val dependencyDirectory = temporaryDirectory.resolve("dependencies")
            val downloader = DependencyBootstrapDownloader(
                mirrors = listOf("http://127.0.0.1:${server.address.port}/repo/"),
                engineOptions = DownloadEngineOptions(
                    fileConcurrency = 4,
                    connectionConcurrency = 6,
                    rangeThresholdBytes = Long.MAX_VALUE,
                    mirrorHedgeDelayMillis = 0L,
                ),
            )

            downloader.download(dependencyDirectory, manifest)

            assertEquals(2, requestCount.get())
            assertTrue(maximumActive.get() >= 2, "dependencies were not downloaded concurrently")
            payloads.forEach { (name, bytes) ->
                assertArrayEquals(bytes, Files.readAllBytes(dependencyDirectory.resolve("${sha256(bytes)}.jar")))
                assertTrue(!Files.exists(dependencyDirectory.resolve(name)))
            }

            downloader.download(dependencyDirectory, manifest)

            assertEquals(2, requestCount.get(), "verified cache files should avoid network requests")
        } finally {
            server.stop(0)
            executor.shutdownNow()
        }
    }

    private fun sha256(bytes: ByteArray): String =
        MessageDigest.getInstance("SHA-256")
            .digest(bytes)
            .joinToString("") { byte -> (byte.toInt() and 0xFF).toString(16).padStart(2, '0') }
}
