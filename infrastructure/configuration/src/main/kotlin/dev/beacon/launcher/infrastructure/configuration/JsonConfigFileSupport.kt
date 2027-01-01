package dev.beacon.launcher.infrastructure.configuration

import java.nio.ByteBuffer
import java.nio.channels.FileChannel
import java.nio.file.AtomicMoveNotSupportedException
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.StandardCopyOption
import java.nio.file.StandardOpenOption
import kotlinx.serialization.SerializationException
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.decodeFromJsonElement

internal object JsonConfigFileSupport {
    val json = Json {
        prettyPrint = true
        prettyPrintIndent = "  "
        encodeDefaults = true
        ignoreUnknownKeys = false
    }

    fun readObject(path: Path): JsonObject {
        val source = try {
            Files.readString(path).removePrefix("\uFEFF")
        } catch (cause: Exception) {
            throw InvalidLauncherConfigException(path, "The config file could not be read.", cause)
        }
        val root = try {
            json.parseToJsonElement(source)
        } catch (cause: SerializationException) {
            throw InvalidLauncherConfigException(path, "The config file is not valid JSON for this launcher.", cause)
        } catch (cause: IllegalArgumentException) {
            throw InvalidLauncherConfigException(path, "The config file contains an invalid value.", cause)
        }
        return root as? JsonObject
            ?: throw InvalidLauncherConfigException(path, "The config file must contain a JSON object.")
    }

    inline fun <reified T> decode(path: Path, element: JsonElement): T {
        return try {
            json.decodeFromJsonElement<T>(element)
        } catch (cause: SerializationException) {
            throw InvalidLauncherConfigException(path, "The config file is not valid JSON for this launcher.", cause)
        } catch (cause: IllegalArgumentException) {
            throw InvalidLauncherConfigException(path, "The config file contains an invalid value.", cause)
        }
    }

    inline fun <reified T> encode(value: T): String = json.encodeToString(value)

    fun writeAtomically(path: Path, contents: String) {
        val absolutePath = path.toAbsolutePath().normalize()
        val parent = absolutePath.parent
            ?: error("Config path must have a parent directory: $absolutePath")
        Files.createDirectories(parent)

        val tempFile = Files.createTempFile(parent, ".${absolutePath.fileName}.", ".tmp")
        try {
            val bytes = contents.toByteArray(Charsets.UTF_8)
            FileChannel.open(
                tempFile,
                StandardOpenOption.WRITE,
                StandardOpenOption.TRUNCATE_EXISTING,
            ).use { channel ->
                val buffer = ByteBuffer.wrap(bytes)
                while (buffer.hasRemaining()) {
                    channel.write(buffer)
                }
                channel.force(true)
            }
            try {
                Files.move(
                    tempFile,
                    absolutePath,
                    StandardCopyOption.ATOMIC_MOVE,
                    StandardCopyOption.REPLACE_EXISTING,
                )
            } catch (_: AtomicMoveNotSupportedException) {
                Files.move(tempFile, absolutePath, StandardCopyOption.REPLACE_EXISTING)
            }
        } finally {
            Files.deleteIfExists(tempFile)
        }
    }
}
