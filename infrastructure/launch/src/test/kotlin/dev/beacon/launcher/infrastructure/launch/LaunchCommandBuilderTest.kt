package dev.beacon.launcher.infrastructure.launch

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
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

class LaunchCommandBuilderTest {
    @TempDir
    lateinit var temporaryDirectory: Path

    @Test
    fun `modern arguments substitute account paths and quick play server`() {
        val versionDirectory = Files.createDirectories(temporaryDirectory.resolve("versions/Test"))
        val grant = grant("minecraft-access")
        val input = input(
            versionDirectory = versionDirectory,
            grant = grant,
            jvmArguments = elements(
                """
                [
                  "-Djava.library.path=${'$'}{natives_directory}",
                  "-cp", "${'$'}{classpath}",
                  {"rules": [{"action": "allow", "os": {"name": "windows"}}], "value": "-Dwindows-only=true"},
                  {"rules": [{"action": "allow", "os": {"name": "osx"}}], "value": "-Dmac-only=true"}
                ]
                """.trimIndent(),
            ),
            gameArguments = elements(
                """
                [
                  "--username", "${'$'}{auth_player_name}",
                  "--uuid", "${'$'}{auth_uuid}",
                  "--accessToken", "${'$'}{auth_access_token}",
                  "--userType", "${'$'}{user_type}",
                  {
                    "rules": [{"action": "allow", "features": {"is_quick_play_multiplayer": true}}],
                    "value": ["--quickPlayMultiplayer", "${'$'}{quickPlayMultiplayer}"]
                  }
                ]
                """.trimIndent(),
            ),
            legacyArguments = null,
            autoJoinServer = "mc.example.com:25565",
        )

        val plan = LaunchCommandBuilder(windowsX64()).build(input)

        assertTrue("-Xmx4096m" in plan.command)
        assertTrue("-Dwindows-only=true" in plan.command)
        assertFalse("-Dmac-only=true" in plan.command)
        assertEquals("Alex", plan.command[plan.command.indexOf("--username") + 1])
        assertEquals("00112233445566778899aabbccddeeff", plan.command[plan.command.indexOf("--uuid") + 1])
        assertEquals("minecraft-access", plan.command[plan.command.indexOf("--accessToken") + 1])
        assertEquals("msa", plan.command[plan.command.indexOf("--userType") + 1])
        assertEquals(
            "mc.example.com:25565",
            plan.command[plan.command.indexOf("--quickPlayMultiplayer") + 1],
        )
        assertTrue(plan.command.contains("test.Main"))
    }

    @Test
    fun `legacy arguments append server flags when quick play is unavailable`() {
        val versionDirectory = Files.createDirectories(temporaryDirectory.resolve("versions/Legacy"))
        val input = input(
            versionDirectory = versionDirectory,
            grant = grant("legacy-token"),
            jvmArguments = emptyList(),
            gameArguments = emptyList(),
            legacyArguments = """--username ${'$'}{auth_player_name} --gameDir ${'$'}{game_directory} --versionType Forge""",
            autoJoinServer = "play.example.com",
        )

        val plan = LaunchCommandBuilder(windowsX64()).build(input)

        assertEquals("play.example.com", plan.command[plan.command.indexOf("--server") + 1])
        assertEquals("25565", plan.command[plan.command.indexOf("--port") + 1])
        assertFalse("--quickPlayMultiplayer" in plan.command)
        assertTrue("-cp" in plan.command)
        assertTrue("-Djava.library.path=" in plan.command.joinToString("\n"))
    }

    private fun input(
        versionDirectory: Path,
        grant: AccountAccessGrant,
        jvmArguments: List<JsonElement>,
        gameArguments: List<JsonElement>,
        legacyArguments: String?,
        autoJoinServer: String?,
    ): LaunchPlanInput {
        val minecraftDirectory = temporaryDirectory.resolve("minecraft")
        val librariesDirectory = minecraftDirectory.resolve("libraries")
        val assetsDirectory = minecraftDirectory.resolve("assets")
        val gameDirectory = versionDirectory
        val logFile = temporaryDirectory.resolve("logs/game.log")
        val account = AccountSummary(
            id = AccountId("00112233-4455-6677-8899-aabbccddeeff"),
            displayName = "Alex",
            type = AccountType.MICROSOFT,
        )
        return LaunchPlanInput(
            manifest = LoadedVersionManifest(
                id = "Test",
                mainClass = "test.Main",
                versionType = "release",
                assetIndexId = "17",
                javaMajorVersion = 25,
                jvmArguments = jvmArguments,
                gameArguments = gameArguments,
                legacyMinecraftArguments = legacyArguments,
                libraries = emptyList(),
                loggingFileId = null,
                jarId = "Test",
                clientDownload = null,
                clientJarFolder = null,
                assetIndexDownload = null,
                loggingDownload = null,
                versionFolders = listOf(versionDirectory),
            ),
            request = GameLaunchRequest(
                versionId = VersionId("Test"),
                versionFolderName = "Test",
                account = account,
                minecraftDirectory = minecraftDirectory.toString(),
                dataDirectory = temporaryDirectory.resolve(".bl").toString(),
                options = GameLaunchOptions(
                    memoryMegabytes = 4096,
                    versionIsolation = VersionIsolationMode.ENABLED,
                    autoJoinServer = autoJoinServer,
                ),
            ),
            accessGrant = grant,
            java = LocatedJava(Path.of("D:/Java/bin/javaw.exe"), 25),
            versionDirectory = versionDirectory,
            versionJars = listOf(versionDirectory.resolve("Test.jar")),
            libraryJars = listOf(librariesDirectory.resolve("example.jar")),
            nativesDirectory = temporaryDirectory.resolve(".bl/cache/natives/Test"),
            librariesDirectory = librariesDirectory,
            assetsDirectory = assetsDirectory,
            gameDirectory = gameDirectory,
            logFile = logFile,
        )
    }

    private fun elements(source: String): List<JsonElement> =
        (Json.parseToJsonElement(source) as JsonArray).toList()

    private fun grant(token: String) = AccountAccessGrant(
        accountId = AccountId("00112233-4455-6677-8899-aabbccddeeff"),
        playerName = "Alex",
        playerUuid = "00112233-4455-6677-8899-aabbccddeeff",
        accessToken = token.toCharArray(),
    )

    private fun windowsX64() = LaunchEnvironment(
        osName = "windows",
        osVersion = "10.0",
        osArch = "x86_64",
        pathSeparator = ";",
        environment = emptyMap(),
        javaHome = null,
    )
}
