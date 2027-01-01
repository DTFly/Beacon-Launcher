package dev.beacon.launcher.infrastructure.launch

import dev.beacon.launcher.core.domain.launch.GameLaunchException
import dev.beacon.launcher.core.model.account.AccountAccessGrant
import dev.beacon.launcher.core.model.account.AccountType
import dev.beacon.launcher.core.model.launch.GameLaunchRequest
import dev.beacon.launcher.library.common.path.PathStandards
import java.nio.file.Files
import java.nio.file.Path
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject

internal data class LaunchPlanInput(
    val manifest: LoadedVersionManifest,
    val request: GameLaunchRequest,
    val accessGrant: AccountAccessGrant,
    val java: LocatedJava,
    val versionDirectory: Path,
    val versionJars: List<Path>,
    val libraryJars: List<Path>,
    val nativesDirectory: Path,
    val librariesDirectory: Path,
    val assetsDirectory: Path,
    val gameDirectory: Path,
    val logFile: Path,
)

internal data class LaunchPlan(
    val command: List<String>,
    val gameDirectory: Path,
    val logFile: Path,
)

internal class LaunchCommandBuilder(
    private val environment: LaunchEnvironment,
) {
    fun build(input: LaunchPlanInput): LaunchPlan {
        val manifest = input.manifest
        val request = input.request
        val classpath = (input.libraryJars + input.versionJars)
            .map { PathStandards.normalize(it).toString() }
            .distinct()
            .joinToString(environment.pathSeparator)
        val server = parseServer(request.options.autoJoinServer)
        val features = mapOf("is_quick_play_multiplayer" to (server != null))
        val replacements = replacements(input, classpath, server)

        val versionJvmArguments = expand(manifest.jvmArguments, features, replacements)
        val jvmArguments = mutableListOf<String>()
        if (versionJvmArguments.none { it.startsWith("-Xms") }) {
            jvmArguments += "-Xms${MINIMUM_HEAP_MEGABYTES}m"
        }
        if (versionJvmArguments.none { it.startsWith("-Xmx") }) {
            jvmArguments += "-Xmx${request.options.memoryMegabytes}m"
        }
        if (versionJvmArguments.none { it.equals("-Dfile.encoding=UTF-8", ignoreCase = true) }) {
            jvmArguments += "-Dfile.encoding=UTF-8"
        }
        jvmArguments += versionJvmArguments
        if (jvmArguments.none { it.startsWith("-Djava.library.path=") }) {
            jvmArguments += "-Djava.library.path=${input.nativesDirectory}"
        }
        val logConfig = input.manifest.loggingFileId
            ?.let { id -> input.assetsDirectory.resolve("log_configs").resolve(id) }
            ?.takeIf(Files::isRegularFile)
            ?: input.versionDirectory.resolve("log4j2.xml").takeIf(Files::isRegularFile)
        if (
            logConfig != null &&
            jvmArguments.none { it.startsWith("-Dlog4j.configurationFile=") }
        ) {
            jvmArguments += "-Dlog4j.configurationFile=${PathStandards.normalize(logConfig)}"
        }
        if (jvmArguments.none { it == "-cp" || it == "-classpath" }) {
            jvmArguments += listOf("-cp", classpath)
        }

        val gameArguments = if (manifest.gameArguments.isNotEmpty()) {
            expand(manifest.gameArguments, features, replacements)
        } else {
            manifest.legacyMinecraftArguments
                ?.trim()
                ?.takeIf(String::isNotEmpty)
                ?.split(ARGUMENT_WHITESPACE)
                ?.map { substitute(it, replacements) }
                .orEmpty()
        }.toMutableList()
        if (server != null && "--quickPlayMultiplayer" !in gameArguments) {
            gameArguments += listOf("--server", server.host, "--port", server.port.toString())
        }

        return LaunchPlan(
            command = listOf(input.java.executable.toString()) +
                jvmArguments +
                manifest.mainClass +
                gameArguments,
            gameDirectory = input.gameDirectory,
            logFile = input.logFile,
        )
    }

    private fun expand(
        arguments: List<JsonElement>,
        features: Map<String, Boolean>,
        replacements: Map<String, String>,
    ): List<String> {
        val result = mutableListOf<String>()
        for (element in arguments) {
            when (element) {
                is JsonObject -> {
                    if (!element.arrayOrNull("rules").allows(environment, features)) {
                        continue
                    }
                    val values = element["value"]?.asArgumentStrings().orEmpty()
                    result += values.map { substitute(it, replacements) }
                }

                else -> {
                    result += element.asArgumentStrings().map { substitute(it, replacements) }
                }
            }
        }
        return result
    }

    private fun replacements(
        input: LaunchPlanInput,
        classpath: String,
        server: ServerTarget?,
    ): Map<String, String> {
        val account = input.request.account
        val uuid = account.id.value.replace("-", "")
        val accessToken = input.accessGrant.revealAccessToken()
        val userType = when (account.type) {
            AccountType.MICROSOFT -> "msa"
            AccountType.OFFLINE -> "legacy"
            AccountType.THIRD_PARTY -> "mojang"
        }
        val dataDirectory = PathStandards.normalize(Path.of(input.request.dataDirectory))
        return mapOf(
            "auth_player_name" to account.displayName,
            "auth_uuid" to uuid,
            "auth_access_token" to accessToken,
            "auth_session" to "$accessToken:$uuid",
            "auth_xuid" to "0",
            "clientid" to "0",
            "user_type" to userType,
            "user_properties" to "{}",
            "version_name" to input.request.versionFolderName,
            "version_type" to input.manifest.versionType,
            "game_directory" to input.gameDirectory.toString(),
            "game_assets" to input.assetsDirectory.toString(),
            "assets_root" to input.assetsDirectory.toString(),
            "assets_index_name" to input.manifest.assetIndexId,
            "library_directory" to input.librariesDirectory.toString(),
            "natives_directory" to input.nativesDirectory.toString(),
            "primary_jar" to input.versionJars.lastOrNull()?.toString().orEmpty(),
            "classpath" to classpath,
            "classpath_separator" to environment.pathSeparator,
            "launcher_name" to LAUNCHER_NAME,
            "launcher_version" to LAUNCHER_VERSION,
            "resolution_width" to "854",
            "resolution_height" to "480",
            "quickPlayPath" to dataDirectory.resolve("quickPlay").toString(),
            "quickPlaySingleplayer" to "",
            "quickPlayMultiplayer" to server?.address.orEmpty(),
            "quickPlayRealms" to "",
        )
    }

    private fun substitute(token: String, replacements: Map<String, String>): String =
        PLACEHOLDER_PATTERN.replace(token) { match ->
            replacements[match.groupValues[1]] ?: match.value
        }

    private fun parseServer(raw: String?): ServerTarget? {
        val input = raw?.trim()?.takeIf(String::isNotEmpty) ?: return null
        if (input.any(Char::isWhitespace) || input.contains("://")) {
            throw GameLaunchException("自动进入服务器地址格式无效：$input")
        }
        val host: String
        val port: Int
        if (input.startsWith('[')) {
            val closing = input.indexOf(']')
            if (closing <= 1) throw GameLaunchException("自动进入服务器地址格式无效：$input")
            host = input.substring(1, closing)
            val suffix = input.substring(closing + 1)
            port = when {
                suffix.isEmpty() -> DEFAULT_SERVER_PORT
                suffix.startsWith(':') -> parsePort(suffix.substring(1), input)
                else -> throw GameLaunchException("自动进入服务器地址格式无效：$input")
            }
        } else if (input.count { it == ':' } == 1) {
            host = input.substringBefore(':')
            port = parsePort(input.substringAfter(':'), input)
        } else {
            host = input
            port = DEFAULT_SERVER_PORT
        }
        if (host.isBlank()) throw GameLaunchException("自动进入服务器地址格式无效：$input")
        return ServerTarget(host, port, if (host.contains(':')) "[$host]:$port" else "$host:$port")
    }

    private fun parsePort(raw: String, fullAddress: String): Int =
        raw.toIntOrNull()?.takeIf { it in 1..65535 }
            ?: throw GameLaunchException("自动进入服务器端口无效：$fullAddress")

    private data class ServerTarget(
        val host: String,
        val port: Int,
        val address: String,
    )

    private companion object {
        const val MINIMUM_HEAP_MEGABYTES = 512
        const val DEFAULT_SERVER_PORT = 25565
        const val LAUNCHER_NAME = "BeaconLauncher"
        const val LAUNCHER_VERSION = "0.1.0"
        val ARGUMENT_WHITESPACE = Regex("\\s+")
        val PLACEHOLDER_PATTERN = Regex("""\$\{([^}]+)}""")
    }
}
