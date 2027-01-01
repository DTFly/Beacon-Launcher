package dev.beacon.launcher.infrastructure.download

import com.sun.net.httpserver.HttpExchange
import com.sun.net.httpserver.HttpServer
import java.net.InetSocketAddress
import java.nio.file.Files
import java.nio.file.Path
import java.security.MessageDigest
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import org.junit.jupiter.api.Assertions.assertArrayEquals
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

class FileDownloadEngineTest {
    @TempDir
    lateinit var temporaryDirectory: Path

    @Test
    fun `downloads concurrently verifies content and skips complete files`() {
        val active = AtomicInteger(0)
        val maximumActive = AtomicInteger(0)
        val payloads = (0 until 8).associateWith { index ->
            "file-$index-".repeat(8_000).toByteArray()
        }
        val server = startServer { exchange ->
            val index = exchange.requestURI.path.substringAfterLast('/').toInt()
            val nowActive = active.incrementAndGet()
            maximumActive.accumulateAndGet(nowActive, ::maxOf)
            try {
                Thread.sleep(120)
                respond(exchange, 200, payloads.getValue(index))
            } finally {
                active.decrementAndGet()
            }
        }
        try {
            val requests = payloads.map { (index, bytes) ->
                DownloadRequest(
                    destination = temporaryDirectory.resolve("file-$index.bin"),
                    sources = listOf("${server.baseUrl}/file/$index"),
                    size = bytes.size.toLong(),
                    digests = listOf(FileDigest(DigestAlgorithm.SHA256, sha256(bytes))),
                    label = "file-$index",
                )
            }
            val options = DownloadEngineOptions(
                fileConcurrency = 8,
                connectionConcurrency = 12,
                rangeThresholdBytes = Long.MAX_VALUE,
                mirrorHedgeDelayMillis = 0L,
            )
            FileDownloadEngine(options).use { engine ->
                val first = engine.downloadAll(requests)
                assertEquals(8, first.downloadedFiles)
                assertEquals(0, first.skippedFiles)
                assertTrue(maximumActive.get() >= 4, "downloads did not run concurrently")

                val second = engine.downloadAll(requests)
                assertEquals(0, second.downloadedFiles)
                assertEquals(8, second.skippedFiles)
            }
            payloads.forEach { (index, bytes) ->
                assertArrayEquals(bytes, Files.readAllBytes(temporaryDirectory.resolve("file-$index.bin")))
            }
        } finally {
            server.close()
        }
    }

    @Test
    fun `large files use parallel range requests across mirrors`() {
        val payload = ByteArray(8_192) { index -> (index % 251).toByte() }
        val requestsA = AtomicInteger(0)
        val requestsB = AtomicInteger(0)
        val serverA = startRangeServer(payload, requestsA)
        val serverB = startRangeServer(payload, requestsB)
        try {
            val destination = temporaryDirectory.resolve("large.bin")
            val request = DownloadRequest(
                destination = destination,
                sources = listOf("${serverA.baseUrl}/file", "${serverB.baseUrl}/file"),
                size = payload.size.toLong(),
                digests = listOf(FileDigest(DigestAlgorithm.SHA256, sha256(payload))),
                label = "large.bin",
            )
            FileDownloadEngine(
                DownloadEngineOptions(
                    fileConcurrency = 2,
                    connectionConcurrency = 8,
                    rangeThresholdBytes = 1_024L,
                    rangeChunkBytes = 1_024L,
                    maxRangeConnectionsPerFile = 4,
                    mirrorHedgeDelayMillis = 0L,
                ),
            ).use { engine ->
                val summary = engine.downloadAll(listOf(request))
                assertEquals(1, summary.downloadedFiles)
            }
            assertArrayEquals(payload, Files.readAllBytes(destination))
            assertTrue(requestsA.get() >= 2, "first mirror received no range segment")
            assertTrue(requestsB.get() >= 2, "second mirror received no range segment")
        } finally {
            serverA.close()
            serverB.close()
        }
    }

    @Test
    fun `server without range support falls back to a single full download`() {
        val payload = ByteArray(4_096) { index -> (index % 199).toByte() }
        val rangeRequests = AtomicInteger(0)
        val fullRequests = AtomicInteger(0)
        val server = startServer { exchange ->
            if (exchange.requestHeaders.getFirst("Range") != null) {
                rangeRequests.incrementAndGet()
            } else {
                fullRequests.incrementAndGet()
            }
            respond(exchange, 200, payload)
        }
        try {
            val destination = temporaryDirectory.resolve("fallback.bin")
            val request = DownloadRequest(
                destination = destination,
                sources = listOf("${server.baseUrl}/file"),
                size = payload.size.toLong(),
                digests = listOf(FileDigest(DigestAlgorithm.SHA256, sha256(payload))),
                label = "fallback.bin",
            )
            FileDownloadEngine(
                DownloadEngineOptions(
                    fileConcurrency = 2,
                    connectionConcurrency = 4,
                    rangeThresholdBytes = 512L,
                    rangeChunkBytes = 512L,
                    mirrorHedgeDelayMillis = 0L,
                ),
            ).use { engine ->
                engine.downloadAll(listOf(request))
            }
            assertArrayEquals(payload, Files.readAllBytes(destination))
            assertTrue(rangeRequests.get() >= 1, "engine did not probe range support")
            assertEquals(1, fullRequests.get(), "fallback should use one full request")
        } finally {
            server.close()
        }
    }

    @Test
    fun `hedged mirrors choose the fast source without waiting for the slow source`() {
        val payload = "fast-mirror-payload".repeat(2_000).toByteArray()
        val slowServer = startServer { exchange ->
            try {
                Thread.sleep(700)
            } catch (_: InterruptedException) {
                Thread.currentThread().interrupt()
                return@startServer
            }
            try {
                respond(exchange, 200, payload)
            } catch (_: java.io.IOException) {
                exchange.close()
            }
        }
        val fastServer = startServer { exchange -> respond(exchange, 200, payload) }
        try {
            val destination = temporaryDirectory.resolve("hedged.bin")
            val request = DownloadRequest(
                destination = destination,
                sources = listOf("${slowServer.baseUrl}/slow", "${fastServer.baseUrl}/fast"),
                size = payload.size.toLong(),
                digests = listOf(FileDigest(DigestAlgorithm.SHA256, sha256(payload))),
                label = "hedged.bin",
            )
            val startedAt = System.nanoTime()
            FileDownloadEngine(
                DownloadEngineOptions(
                    fileConcurrency = 2,
                    connectionConcurrency = 4,
                    rangeThresholdBytes = Long.MAX_VALUE,
                    mirrorHedgeDelayMillis = 40L,
                    requestTimeout = java.time.Duration.ofSeconds(5),
                ),
            ).use { engine -> engine.downloadAll(listOf(request)) }
            val elapsedMillis = TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - startedAt)
            assertTrue(elapsedMillis < 500, "mirror hedge waited $elapsedMillis ms for slow source")
            assertArrayEquals(payload, Files.readAllBytes(destination))
        } finally {
            slowServer.close()
            fastServer.close()
        }
    }

    @Test
    fun `rate limited mirror immediately falls back to the healthy mirror`() {
        val payload = "rate-limit-fallback".repeat(1_000).toByteArray()
        val limitedRequests = AtomicInteger(0)
        val limitedServer = startServer { exchange ->
            limitedRequests.incrementAndGet()
            exchange.responseHeaders.add("Retry-After", "2")
            respond(exchange, 429, "limited".toByteArray())
        }
        val healthyServer = startServer { exchange -> respond(exchange, 200, payload) }
        try {
            val destination = temporaryDirectory.resolve("rate-limited.bin")
            FileDownloadEngine(
                DownloadEngineOptions(
                    fileConcurrency = 2,
                    connectionConcurrency = 4,
                    rangeThresholdBytes = Long.MAX_VALUE,
                    mirrorHedgeDelayMillis = 200L,
                ),
            ).use { engine ->
                engine.downloadAll(
                    listOf(
                        DownloadRequest(
                            destination = destination,
                            sources = listOf(
                                "${limitedServer.baseUrl}/limited",
                                "${healthyServer.baseUrl}/healthy",
                            ),
                            size = payload.size.toLong(),
                            digests = listOf(FileDigest(DigestAlgorithm.SHA256, sha256(payload))),
                            label = "rate-limited.bin",
                        ),
                    ),
                )
            }
            assertArrayEquals(payload, Files.readAllBytes(destination))
            assertEquals(1, limitedRequests.get(), "rate limited mirror should not be retried serially")
        } finally {
            limitedServer.close()
            healthyServer.close()
        }
    }

    @Test
    fun `stalled response body times out and falls back to a healthy mirror`() {
        val payload = "stalled-mirror-payload".repeat(500).toByteArray()
        val stalledRequests = AtomicInteger(0)
        val stalledServer = startServer { exchange ->
            stalledRequests.incrementAndGet()
            exchange.sendResponseHeaders(200, 0)
            try {
                exchange.responseBody.write(payload)
                exchange.responseBody.flush()
                Thread.sleep(1_200)
            } catch (_: InterruptedException) {
                Thread.currentThread().interrupt()
            } finally {
                try {
                    exchange.close()
                } catch (_: Exception) {
                    // Best-effort server cleanup.
                }
            }
        }
        val healthyServer = startServer { exchange -> respond(exchange, 200, payload) }
        try {
            val destination = temporaryDirectory.resolve("stalled.bin")
            val startedAt = System.nanoTime()
            FileDownloadEngine(
                DownloadEngineOptions(
                    fileConcurrency = 2,
                    connectionConcurrency = 4,
                    rangeThresholdBytes = Long.MAX_VALUE,
                    mirrorHedgeDelayMillis = 5_000L,
                    requestTimeout = java.time.Duration.ofMillis(400L),
                ),
            ).use { engine ->
                engine.downloadAll(
                    listOf(
                        DownloadRequest(
                            destination = destination,
                            sources = listOf(
                                "${stalledServer.baseUrl}/stalled",
                                "${healthyServer.baseUrl}/healthy",
                            ),
                            size = payload.size.toLong(),
                            digests = listOf(FileDigest(DigestAlgorithm.SHA256, sha256(payload))),
                            label = "stalled.bin",
                        ),
                    ),
                )
            }
            val elapsedMillis = TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - startedAt)
            assertTrue(elapsedMillis < 1_000, "stalled response waited $elapsedMillis ms")
            assertArrayEquals(payload, Files.readAllBytes(destination))
            assertEquals(1, stalledRequests.get())
        } finally {
            stalledServer.close()
            healthyServer.close()
        }
    }

    private fun startRangeServer(
        payload: ByteArray,
        requestCount: AtomicInteger,
    ): TestServer = startServer { exchange ->
        requestCount.incrementAndGet()
        val range = exchange.requestHeaders.getFirst("Range")
        if (range == null) {
            respond(exchange, 200, payload)
            return@startServer
        }
        val match = Regex("bytes=(\\d+)-(\\d+)").matchEntire(range)
            ?: error("Invalid range: $range")
        val start = match.groupValues[1].toInt()
        val end = match.groupValues[2].toInt()
        val slice = payload.copyOfRange(start, end + 1)
        exchange.responseHeaders.add("Content-Range", "bytes $start-$end/${payload.size}")
        exchange.responseHeaders.add("Accept-Ranges", "bytes")
        respond(exchange, 206, slice)
    }

    private fun startServer(handler: (HttpExchange) -> Unit): TestServer {
        val executor = Executors.newFixedThreadPool(12)
        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        server.executor = executor
        server.createContext("/") { exchange ->
            try {
                handler(exchange)
            } catch (_: Exception) {
                try {
                    exchange.close()
                } catch (_: Exception) {
                    // Best-effort server cleanup.
                }
            }
        }
        server.start()
        return TestServer(server, executor)
    }

    private fun respond(exchange: HttpExchange, status: Int, bytes: ByteArray) {
        exchange.sendResponseHeaders(status, bytes.size.toLong())
        exchange.responseBody.use { output -> output.write(bytes) }
    }

    private fun sha256(bytes: ByteArray): String =
        MessageDigest.getInstance("SHA-256")
            .digest(bytes)
            .joinToString("") { byte -> (byte.toInt() and 0xFF).toString(16).padStart(2, '0') }

    private class TestServer(
        private val server: HttpServer,
        private val executor: java.util.concurrent.ExecutorService,
    ) : AutoCloseable {
        val baseUrl: String = "http://127.0.0.1:${server.address.port}"

        override fun close() {
            server.stop(0)
            executor.shutdownNow()
        }
    }
}
