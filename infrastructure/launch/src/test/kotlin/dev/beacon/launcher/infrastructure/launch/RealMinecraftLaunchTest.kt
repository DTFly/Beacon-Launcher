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
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.condition.EnabledIfEnvironmentVariable
import org.junit.jupiter.api.condition.EnabledOnOs
import org.junit.jupiter.api.condition.OS

@EnabledOnOs(OS.WINDOWS)
@EnabledIfEnvironmentVariable(named = "BEACON_REAL_LAUNCH_TEST", matches = "true")
class RealMinecraftLaunchTest {
    @Test
    fun `all local version manifests build complete launch plans`() {
        val testRoot = sharedGameFixture()
        val minecraftDirectory = testRoot.resolve(".minecraft")
        val account = AccountSummary(
            id = AccountId("00112233-4455-6677-8899-aabbccddeeff"),
            displayName = "BeaconTest",
            type = AccountType.OFFLINE,
        )
        val grant = AccountAccessGrant(
            accountId = account.id,
            playerName = account.displayName,
            playerUuid = account.id.value,
            accessToken = "0".toCharArray(),
        )
        val launcher = MinecraftGameLauncher()
        val expected = mapOf(
            "26.1.2-Fabric 0.20.0" to "net.fabricmc.loader.impl.launch.knot.KnotClient",
            "Astral Trail" to "cpw.mods.bootstraplauncher.BootstrapLauncher",
            "Chapter of Yuusha 3" to "cpw.mods.bootstraplauncher.BootstrapLauncher",
            "GreedyCraft2" to "top.outlands.foundation.boot.Foundation",
        )
        try {
            for ((versionName, mainClass) in expected) {
                val plan = launcher.prepareLaunch(
                    GameLaunchRequest(
                        versionId = VersionId(versionName),
                        versionFolderName = versionName,
                        account = account,
                        minecraftDirectory = minecraftDirectory.toString(),
                        dataDirectory = testRoot.resolve(".bl").toString(),
                        options = GameLaunchOptions(
                            memoryMegabytes = 2048,
                            versionIsolation = VersionIsolationMode.DISABLED,
                        ),
                    ),
                    grant,
                )

                assertTrue(plan.command.contains(mainClass), "$versionName missing main class")
                assertTrue("-Xmx2048m" in plan.command, "$versionName missing heap limit")
                assertTrue("-cp" in plan.command, "$versionName missing classpath")
                if (versionName == "GreedyCraft2") {
                    assertTrue("--tweakClass" in plan.command, "GreedyCraft2 missing legacy tweakClass")
                } else {
                    assertTrue("--version" in plan.command, "$versionName missing modern version argument")
                }
            }
        } finally {
            grant.clear()
        }
    }

    @Test
    fun `Fabric test instance reaches a running process`() = runBlocking {
        val testRoot = sharedGameFixture()
        val minecraftDirectory = testRoot.resolve(".minecraft")
        val versionName = "26.1.2-Fabric 0.20.0"
        val account = AccountSummary(
            id = AccountId("00112233-4455-6677-8899-aabbccddeeff"),
            displayName = "BeaconTest",
            type = AccountType.OFFLINE,
        )
        val grant = AccountAccessGrant(
            accountId = account.id,
            playerName = account.displayName,
            playerUuid = account.id.value,
            accessToken = "0".toCharArray(),
        )
        var process: ProcessHandle? = null
        try {
            val session = MinecraftGameLauncher().launch(
                GameLaunchRequest(
                    versionId = VersionId(versionName),
                    versionFolderName = versionName,
                    account = account,
                    minecraftDirectory = minecraftDirectory.toString(),
                    dataDirectory = testRoot.resolve(".bl").toString(),
                    options = GameLaunchOptions(
                        memoryMegabytes = 2048,
                        versionIsolation = VersionIsolationMode.ENABLED,
                    ),
                ),
                grant,
            )
            val gameProcess = ProcessHandle.of(session.processId).orElseThrow()
            process = gameProcess
            val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(10)
            while (gameProcess.isAlive && System.nanoTime() < deadline) {
                delay(250)
            }
            val log = Files.readString(Path.of(session.logFile)).takeLast(6_000)
            assertTrue(gameProcess.isAlive, "Minecraft process exited early:\n$log")
        } finally {
            grant.clear()
            process?.takeIf(ProcessHandle::isAlive)?.let { handle ->
                try {
                    ProcessBuilder("taskkill.exe", "/PID", handle.pid().toString(), "/T", "/F")
                        .redirectErrorStream(true)
                        .redirectOutput(ProcessBuilder.Redirect.DISCARD)
                        .start()
                        .waitFor(5, TimeUnit.SECONDS)
                } catch (_: Exception) {
                    // The test process is best-effort cleanup only.
                }
            }
        }
    }

    private fun sharedGameFixture(): Path {
        val configuredRoot = System.getProperty("beacon.testDirectory")
            ?.takeIf(String::isNotBlank)
            ?: error("Set the beacon.testDirectory Gradle property or system property first")
        return Path.of(configuredRoot).resolve("SharedGameFixture")
    }
}
