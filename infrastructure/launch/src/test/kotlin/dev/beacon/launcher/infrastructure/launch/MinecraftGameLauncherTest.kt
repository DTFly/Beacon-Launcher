package dev.beacon.launcher.infrastructure.launch

import dev.beacon.launcher.core.domain.launch.GameLaunchException
import dev.beacon.launcher.core.model.account.AccountAccessGrant
import dev.beacon.launcher.core.model.account.AccountId
import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.account.AccountType
import dev.beacon.launcher.core.model.config.VersionIsolationMode
import dev.beacon.launcher.core.model.launch.GameLaunchOptions
import dev.beacon.launcher.core.model.launch.GameLaunchRequest
import dev.beacon.launcher.core.model.version.VersionId
import java.nio.file.Files
import java.nio.file.Path
import kotlinx.coroutines.runBlocking
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

class MinecraftGameLauncherTest {
    @TempDir
    lateinit var temporaryDirectory: Path

    @Test
    fun `missing assets produces a clear error without writing game output into launcher data`() {
        val minecraftDirectory = temporaryDirectory.resolve("minecraft")
        val versionDirectory = Files.createDirectories(minecraftDirectory.resolve("versions/Test"))
        Files.writeString(
            versionDirectory.resolve("Test.json"),
            """
            {
              "id": "Test",
              "mainClass": "test.Main",
              "assetIndex": {"id": "missing"},
              "assets": "missing",
              "javaVersion": {"majorVersion": 17},
              "libraries": [],
              "arguments": {"game": ["--username", "${'$'}{auth_player_name}"]}
            }
            """.trimIndent(),
        )
        val account = AccountSummary(
            id = AccountId("00112233-4455-6677-8899-aabbccddeeff"),
            displayName = "TestPlayer",
            type = AccountType.OFFLINE,
        )
        val grant = AccountAccessGrant(
            accountId = account.id,
            playerName = account.displayName,
            playerUuid = account.id.value,
            accessToken = "0".toCharArray(),
        )
        val dataDirectory = temporaryDirectory.resolve(".bl")
        try {
            val error = assertThrows(GameLaunchException::class.java) {
                runBlocking {
                    MinecraftGameLauncher().launch(
                        GameLaunchRequest(
                            versionId = VersionId("Test"),
                            versionFolderName = "Test",
                            account = account,
                            minecraftDirectory = minecraftDirectory.toString(),
                            dataDirectory = dataDirectory.toString(),
                            options = GameLaunchOptions(
                                memoryMegabytes = 2048,
                                versionIsolation = VersionIsolationMode.DISABLED,
                            ),
                        ),
                        grant,
                    )
                }
            }

            assertTrue(error.message.orEmpty().contains("缺少资源索引"))
            assertFalse(Files.exists(dataDirectory.resolve("logs")))
        } finally {
            grant.clear()
        }
    }
}
