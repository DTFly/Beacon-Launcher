package dev.beacon.launcher.infrastructure.launch

import com.sun.net.httpserver.HttpExchange
import com.sun.net.httpserver.HttpServer
import dev.beacon.launcher.core.model.account.AccountId
import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.account.AccountType
import dev.beacon.launcher.core.model.config.VersionIsolationMode
import dev.beacon.launcher.core.model.launch.FileCompletionPhase
import dev.beacon.launcher.core.model.launch.FileCompletionProgress
import dev.beacon.launcher.core.model.launch.GameLaunchOptions
import dev.beacon.launcher.core.model.launch.GameLaunchRequest
import dev.beacon.launcher.core.model.version.VersionId
import dev.beacon.launcher.infrastructure.download.DownloadEngineOptions
import dev.beacon.launcher.infrastructure.download.FileDownloadEngine
import java.net.InetSocketAddress
import java.nio.file.Files
import java.nio.file.Path
import java.security.MessageDigest
import java.util.concurrent.Executors
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

class MinecraftFileCompleterTest {
    @TempDir
    lateinit var temporaryDirectory: Path

    @Test
    fun `missing client library assets and log config are downloaded and verified`() = runBlocking {
        val clientBytes = "client-jar-content".toByteArray()
        val libraryBytes = "library-content".toByteArray()
        val assetBytes = "asset-content".toByteArray()
        val logBytes = "<Configuration/>".toByteArray()
        val assetHash = sha1(assetBytes)
        val indexBytes = """{"objects":{"minecraft/test.txt":{"hash":"$assetHash","size":${assetBytes.size}}}}"""
            .toByteArray()
        val indexHash = sha1(indexBytes)
        val clientHash = sha1(clientBytes)
        val libraryHash = sha1(libraryBytes)
        val logHash = sha1(logBytes)
        val prefix = assetHash.substring(0, 2)

        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        server.executor = Executors.newFixedThreadPool(4)
        server.createContext("/") { exchange ->
            when (exchange.requestURI.path) {
                "/client.jar" -> respond(exchange, clientBytes)
                "/library.jar" -> respond(exchange, libraryBytes)
                "/index.json" -> respond(exchange, indexBytes)
                "/log.xml" -> respond(exchange, logBytes)
                "/objects/$prefix/$assetHash" -> respond(exchange, assetBytes)
                else -> {
                    exchange.sendResponseHeaders(404, -1)
                    exchange.close()
                }
            }
        }
        server.start()
        try {
            val port = server.address.port
            val baseUrl = "http://127.0.0.1:$port"
            val minecraftDirectory = temporaryDirectory.resolve("minecraft")
            val versionName = "TestComplete"
            val versionDirectory = Files.createDirectories(
                minecraftDirectory.resolve("versions").resolve(versionName),
            )
            Files.writeString(
                versionDirectory.resolve("$versionName.json"),
                """
                {
                  "id": "$versionName",
                  "mainClass": "test.Main",
                  "assetIndex": {
                    "id": "test",
                    "url": "$baseUrl/index.json",
                    "sha1": "$indexHash",
                    "size": ${indexBytes.size}
                  },
                  "assets": "test",
                  "javaVersion": {"majorVersion": 17},
                  "downloads": {
                    "client": {
                      "url": "$baseUrl/client.jar",
                      "sha1": "$clientHash",
                      "size": ${clientBytes.size}
                    }
                  },
                  "logging": {
                    "client": {
                      "file": {
                        "id": "client-test.xml",
                        "url": "$baseUrl/log.xml",
                        "sha1": "$logHash",
                        "size": ${logBytes.size}
                      }
                    }
                  },
                  "libraries": [
                    {
                      "name": "com.example:lib:1.0",
                      "downloads": {
                        "artifact": {
                          "path": "com/example/lib/1.0/lib-1.0.jar",
                          "url": "$baseUrl/library.jar",
                          "sha1": "$libraryHash",
                          "size": ${libraryBytes.size}
                        }
                      }
                    }
                  ],
                  "arguments": {
                    "game": ["--username", "${'$'}{auth_player_name}"]
                  }
                }
                """.trimIndent(),
            )
            val account = AccountSummary(
                id = AccountId("00112233-4455-6677-8899-aabbccddeeff"),
                displayName = "TestPlayer",
                type = AccountType.OFFLINE,
            )
            val progress = mutableListOf<FileCompletionProgress>()
            val environment = LaunchEnvironment(
                osName = "windows",
                osVersion = "10.0",
                osArch = "x86_64",
                pathSeparator = ";",
                environment = emptyMap(),
                javaHome = null,
            )
            val engine = FileDownloadEngine(
                DownloadEngineOptions(
                    fileConcurrency = 4,
                    connectionConcurrency = 8,
                    rangeThresholdBytes = Long.MAX_VALUE,
                    mirrorHedgeDelayMillis = 0L,
                    progressIntervalMillis = 0L,
                ),
            )
            val completer = MinecraftFileCompleter(
                environment = environment,
                downloader = engine,
                ioDispatcher = Dispatchers.IO,
                resourceBaseUrl = "$baseUrl/objects",
            )

            try {
                completer.complete(
                    GameLaunchRequest(
                        versionId = VersionId(versionName),
                        versionFolderName = versionName,
                        account = account,
                        minecraftDirectory = minecraftDirectory.toString(),
                        dataDirectory = temporaryDirectory.resolve(".bl").toString(),
                        options = GameLaunchOptions(
                            memoryMegabytes = 2048,
                            versionIsolation = VersionIsolationMode.ENABLED,
                        ),
                    ),
                ) { progress += it }
            } finally {
                engine.close()
            }

            assertEquals(
                clientBytes.toList(),
                Files.readAllBytes(versionDirectory.resolve("$versionName.jar")).toList(),
            )
            assertEquals(
                libraryBytes.toList(),
                Files.readAllBytes(
                    minecraftDirectory.resolve("libraries/com/example/lib/1.0/lib-1.0.jar"),
                ).toList(),
            )
            assertTrue(Files.isRegularFile(minecraftDirectory.resolve("assets/indexes/test.json")))
            assertEquals(
                assetBytes.toList(),
                Files.readAllBytes(minecraftDirectory.resolve("assets/objects/$prefix/$assetHash")).toList(),
            )
            assertTrue(Files.isRegularFile(minecraftDirectory.resolve("assets/log_configs/client-test.xml")))
            assertTrue(progress.any { it.phase == FileCompletionPhase.DOWNLOADING })
            assertEquals(FileCompletionPhase.READY, progress.last().phase)
        } finally {
            server.stop(0)
            (server.executor as? java.util.concurrent.ExecutorService)?.shutdownNow()
        }
    }

    @Test
    fun `official download urls prefer BMCLAPI and keep the original fallback`() {
        assertEquals(
            listOf(
                "https://bmclapi2.bangbang93.com/assets/ab/cdef",
                "https://resources.download.minecraft.net/ab/cdef",
            ),
            minecraftDownloadSources("https://resources.download.minecraft.net/ab/cdef"),
        )
        assertEquals(
            listOf(
                "https://bmclapi2.bangbang93.com/maven/com/example/lib/1.0/lib-1.0.jar",
                "https://libraries.minecraft.net/com/example/lib/1.0/lib-1.0.jar",
            ),
            minecraftDownloadSources("https://libraries.minecraft.net/com/example/lib/1.0/lib-1.0.jar"),
        )
        assertEquals(
            listOf(
                "https://bmclapi2.bangbang93.com/v1/objects/hash/client.jar",
                "https://piston-data.mojang.com/v1/objects/hash/client.jar",
            ),
            minecraftDownloadSources("https://piston-data.mojang.com/v1/objects/hash/client.jar"),
        )
        assertEquals(
            listOf(
                "https://bmclapi2.bangbang93.com/v1/packages/hash/1.21.1.json",
                "https://piston-meta.mojang.com/v1/packages/hash/1.21.1.json",
            ),
            minecraftDownloadSources("https://piston-meta.mojang.com/v1/packages/hash/1.21.1.json"),
        )
        assertEquals(
            listOf(
                "https://bmclapi2.bangbang93.com/maven/net/minecraftforge/forge/1.0/forge-1.0.jar",
                "https://maven.minecraftforge.net/net/minecraftforge/forge/1.0/forge-1.0.jar",
            ),
            minecraftDownloadSources(
                "https://maven.minecraftforge.net/net/minecraftforge/forge/1.0/forge-1.0.jar",
            ),
        )
        assertEquals(
            listOf(
                "https://bmclapi2.bangbang93.com/maven/net/neoforged/neoforge/1.0/neoforge-1.0.jar",
                "https://maven.neoforged.net/releases/net/neoforged/neoforge/1.0/neoforge-1.0.jar",
            ),
            minecraftDownloadSources(
                "https://maven.neoforged.net/releases/net/neoforged/neoforge/1.0/neoforge-1.0.jar",
            ),
        )
        assertEquals(
            listOf("https://example.invalid/file"),
            minecraftDownloadSources("https://example.invalid/file"),
        )
    }

    private fun respond(exchange: HttpExchange, bytes: ByteArray) {
        exchange.sendResponseHeaders(200, bytes.size.toLong())
        exchange.responseBody.use { output -> output.write(bytes) }
    }

    private fun sha1(bytes: ByteArray): String =
        MessageDigest.getInstance("SHA-1")
            .digest(bytes)
            .joinToString("") { byte -> (byte.toInt() and 0xFF).toString(16).padStart(2, '0') }
}
