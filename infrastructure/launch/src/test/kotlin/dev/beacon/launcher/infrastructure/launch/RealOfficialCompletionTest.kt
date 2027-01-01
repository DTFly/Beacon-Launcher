package dev.beacon.launcher.infrastructure.launch

import dev.beacon.launcher.core.model.account.AccountAccessGrant
import dev.beacon.launcher.core.model.account.AccountId
import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.account.AccountType
import dev.beacon.launcher.core.model.config.VersionIsolationMode
import dev.beacon.launcher.core.model.launch.FileCompletionPhase
import dev.beacon.launcher.core.model.launch.FileCompletionProgress
import dev.beacon.launcher.core.model.launch.GameLaunchOptions
import dev.beacon.launcher.core.model.launch.GameLaunchRequest
import dev.beacon.launcher.core.model.version.VersionId
import java.nio.charset.Charset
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
@EnabledIfEnvironmentVariable(named = "BEACON_OFFICIAL_COMPLETION_TEST", matches = "true")
class RealOfficialCompletionTest {
    @Test
    fun `incomplete official version is completed then launched`() = runBlocking {
        val testRoot = System.getenv("BEACON_OFFICIAL_COMPLETION_FIXTURE")
            ?.takeIf(String::isNotBlank)
            ?.let(Path::of)
            ?: System.getProperty("beacon.testDirectory")
                ?.takeIf(String::isNotBlank)
                ?.let(Path::of)
                ?.resolve("OfficialCompletionSmoke")
            ?: error("Set BEACON_OFFICIAL_COMPLETION_FIXTURE or beacon.testDirectory first")
        val minecraftDirectory = testRoot.resolve(".minecraft")
        val versionName = "26.4-pre-3"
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
        val request = GameLaunchRequest(
            versionId = VersionId(versionName),
            versionFolderName = versionName,
            account = account,
            minecraftDirectory = minecraftDirectory.toString(),
            dataDirectory = testRoot.resolve(".bl").toString(),
            options = GameLaunchOptions(
                memoryMegabytes = 2048,
                versionIsolation = VersionIsolationMode.ENABLED,
            ),
        )
        var process: ProcessHandle? = null
        try {
            var lastProgress = FileCompletionProgress(phase = FileCompletionPhase.CHECKING)
            val startedAt = System.nanoTime()
            MinecraftFileCompleter().complete(request) { progress -> lastProgress = progress }
            val completionMillis = (System.nanoTime() - startedAt) / 1_000_000

            val session = MinecraftGameLauncher().launch(request, grant)
            val gameProcess = ProcessHandle.of(session.processId).orElseThrow()
            process = gameProcess
            val logPath = Path.of(session.logFile)
            val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(90)
            var reachedResourceLoading = false
            while (gameProcess.isAlive && System.nanoTime() < deadline) {
                val log = runCatching { Files.readString(logPath) }.getOrDefault("")
                if (log.contains("Reloading ResourceManager") || log.contains("Created: ")) {
                    reachedResourceLoading = true
                    break
                }
                delay(500)
            }
            delay(1_000)
            val log = runCatching {
                Files.readString(logPath, Charset.defaultCharset()).takeLast(6_000)
            }.getOrDefault("")
            println(
                "official-completion-ms=$completionMillis " +
                    "downloaded=${lastProgress.completedFiles}/${lastProgress.totalFiles} " +
                    "resourceLoading=$reachedResourceLoading",
            )
            assertTrue(
                reachedResourceLoading && gameProcess.isAlive,
                "Official version did not reach resource loading or exited early:\n$log",
            )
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
                    // Best-effort test cleanup.
                }
            }
        }
    }
}
