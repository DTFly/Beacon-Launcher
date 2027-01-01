package dev.beacon.launcher.infrastructure.catalog

import com.sun.net.httpserver.HttpExchange
import com.sun.net.httpserver.HttpServer
import dev.beacon.launcher.core.model.catalog.CatalogCategory
import dev.beacon.launcher.core.model.catalog.CatalogEntryKind
import dev.beacon.launcher.core.model.catalog.CatalogLoader
import dev.beacon.launcher.core.model.catalog.CatalogOrigin
import dev.beacon.launcher.core.model.catalog.CatalogQuery
import dev.beacon.launcher.core.model.catalog.CatalogSource
import dev.beacon.launcher.infrastructure.download.FileDownloadEngine
import java.net.InetSocketAddress
import java.nio.charset.StandardCharsets
import kotlinx.coroutines.runBlocking
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class DefaultCatalogServiceTest {
    @Test
    fun `vanilla search parses the BMCLAPI version manifest`() = withServer(
        mapOf(
            "/mc/game/version_manifest_v2.json" to { exchange ->
                respond(
                    exchange,
                    Response(
                        200,
                        """{"versions":[{"id":"1.21.1","type":"release","url":"https://example.invalid/1.21.1.json","releaseTime":"2024-08-08T12:00:00+00:00","sha1":"0123456789012345678901234567890123456789"}]}""",
                    ),
                )
            },
        ),
    ) { baseUrl ->
        withService(CatalogEndpoints(bmclapi = baseUrl)) { service ->
            val result = service.search(CatalogQuery(CatalogCategory.VANILLA, text = "1.21"))

            assertEquals(1, result.entries.size)
            assertEquals("1.21.1", result.entries.single().title)
            assertEquals(CatalogEntryKind.GAME_VERSION, result.entries.single().kind)
            assertEquals(CatalogOrigin.BMCLAPI, result.entries.single().origin)
        }
    }

    @Test
    fun `Modrinth falls back to MCIM when the official endpoint fails`() = withServer(
        mapOf(
            "/modrinth/v2/search" to { exchange -> respond(exchange, Response(503, "unavailable")) },
            "/mcim/modrinth/v2/search" to { exchange ->
                respond(
                    exchange,
                    Response(
                        200,
                        """{"hits":[{"project_id":"P7dR8mSH","slug":"fabric-api","title":"Fabric API","description":"Core API","author":"FabricMC","categories":["fabric"],"versions":["1.21.1"],"downloads":12345,"date_modified":"2026-01-02T03:04:05Z"}]}""",
                    ),
                )
            },
        ),
    ) { baseUrl ->
        val endpoints = CatalogEndpoints(
            modrinthApi = "$baseUrl/modrinth/v2",
            modrinthMirrorApi = "$baseUrl/mcim/modrinth/v2",
            curseForgeApi = "$baseUrl/cf/v1",
            curseForgeMirrorApi = "$baseUrl/mcim/cf/v1",
        )
        withService(endpoints) { service ->
            val result = service.search(
                CatalogQuery(CatalogCategory.MOD, CatalogSource.MODRINTH, text = "fabric"),
            )

            assertEquals("Fabric API", result.entries.single().title)
            assertEquals(CatalogOrigin.MCIM_MODRINTH, result.entries.single().origin)
        }
    }

    @Test
    fun `CurseForge direct search sends the injected API key`() = withServer(
        mapOf(
            "/cf/v1/mods/search" to { exchange ->
                assertEquals("catalog-test-key", exchange.requestHeaders.getFirst("x-api-key"))
                respond(
                    exchange,
                    Response(
                        200,
                        """{"data":[{"id":238222,"name":"Just Enough Items","summary":"Recipe viewer","downloadCount":900000,"authors":[{"name":"mezz"}],"latestFilesIndexes":[{"gameVersion":"1.21.1","modLoader":6}]}]}""",
                    ),
                )
            },
        ),
    ) { baseUrl ->
        withService(
            endpoints = CatalogEndpoints(curseForgeApi = "$baseUrl/cf/v1"),
            curseForgeApiKey = "catalog-test-key",
        ) { service ->
            val result = service.search(
                CatalogQuery(CatalogCategory.MOD, CatalogSource.CURSEFORGE, text = "items"),
            )

            assertEquals("Just Enough Items", result.entries.single().title)
            assertEquals(CatalogOrigin.CURSEFORGE, result.entries.single().origin)
            assertEquals("mezz", result.entries.single().author)
        }
    }

    @Test
    fun `original page lists Forge NeoForge Fabric and Quilt loader versions`() = withServer(
        mapOf(
            "/forge/minecraft/1.21.1" to { exchange ->
                respond(exchange, Response(200, """[{"version":"54.0.0","mcversion":"1.21.1"}]"""))
            },
            "/neoforge/list/1.21.1" to { exchange ->
                respond(exchange, Response(200, """[{"version":"21.1.1","mcversion":"1.21.1"}]"""))
            },
            "/fabric/versions/loader/1.21.1" to { exchange ->
                respond(exchange, Response(200, """[{"loader":{"version":"0.16.0"}}]"""))
            },
            "/quilt/versions/loader/1.21.1" to { exchange ->
                respond(exchange, Response(200, """[{"loader":{"version":"0.20.0"}}]"""))
            },
        ),
    ) { baseUrl ->
        val endpoints = CatalogEndpoints(
            bmclapi = baseUrl,
            fabricMeta = "$baseUrl/fabric",
            quiltMeta = "$baseUrl/quilt",
        )
        withService(endpoints) { service ->
            val loaders = listOf(
                CatalogLoader.FORGE,
                CatalogLoader.NEOFORGE,
                CatalogLoader.FABRIC,
                CatalogLoader.QUILT,
            )
            for (loader in loaders) {
                val result = service.search(
                    CatalogQuery(
                        category = CatalogCategory.VANILLA,
                        minecraftVersion = "1.21.1",
                        loader = loader,
                    ),
                )
                assertTrue(result.entries.isNotEmpty())
                assertEquals(loader, result.entries.single().loaders.single())
            }
        }
    }

    @Test
    fun `catalog file names cannot escape the destination directory`() {
        val name = safeCatalogFileName("../../bad:name?.jar", "fallback.jar")

        assertEquals("bad_name_.jar", name)
        assertTrue(!name.contains('/') && !name.contains('\\'))
    }

    private fun withService(
        endpoints: CatalogEndpoints,
        curseForgeApiKey: String = "",
        block: suspend (DefaultCatalogService) -> Unit,
    ) = runBlocking {
        FileDownloadEngine().use { engine ->
            DefaultCatalogService(engine, curseForgeApiKey, endpoints).use { service ->
                block(service)
            }
        }
    }

    private fun withServer(
        routes: Map<String, (HttpExchange) -> Unit>,
        block: suspend (String) -> Unit,
    ) = runBlocking {
        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        server.createContext("/") { exchange ->
            routes[exchange.requestURI.rawPath]?.invoke(exchange)
                ?: respond(exchange, Response(404, "not found"))
        }
        server.start()
        try {
            block("http://127.0.0.1:${server.address.port}")
        } finally {
            server.stop(0)
        }
    }

    private fun respond(exchange: HttpExchange, response: Response) {
        val bytes = response.body.toByteArray(StandardCharsets.UTF_8)
        exchange.responseHeaders.add("Content-Type", "application/json")
        exchange.sendResponseHeaders(response.status, bytes.size.toLong())
        exchange.responseBody.use { it.write(bytes) }
    }

    private data class Response(val status: Int, val body: String)
}
