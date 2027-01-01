package dev.beacon.launcher.infrastructure.launch

import java.nio.file.Path
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class LibraryResolverTest {
    @Test
    fun `windows x64 selects only compatible libraries and native jars`() {
        val libraries = parseLibraries(
            """
            [
              {
                "name": "com.example:base:1.0",
                "downloads": {"artifact": {"path": "com/example/base/1.0/base-1.0.jar"}}
              },
              {
                "name": "com.example:mac-only:1.0",
                "downloads": {"artifact": {"path": "com/example/mac-only/1.0/mac-only-1.0.jar"}},
                "rules": [{"action": "allow", "os": {"name": "osx"}}]
              },
              {
                "name": "org.lwjgl:lwjgl:3.4.1:natives-windows",
                "downloads": {"artifact": {"path": "org/lwjgl/lwjgl/3.4.1/lwjgl-3.4.1-natives-windows.jar"}},
                "rules": [{"action": "allow", "os": {"name": "windows"}}]
              },
              {
                "name": "org.lwjgl:lwjgl:3.4.1:natives-windows-arm64",
                "downloads": {"artifact": {"path": "org/lwjgl/lwjgl/3.4.1/lwjgl-3.4.1-natives-windows-arm64.jar"}},
                "rules": [{"action": "allow", "os": {"name": "windows"}}]
              },
              {
                "name": "org.lwjgl:lwjgl:3.4.1:natives-windows-x86",
                "downloads": {"artifact": {"path": "org/lwjgl/lwjgl/3.4.1/lwjgl-3.4.1-natives-windows-x86.jar"}},
                "rules": [{"action": "allow", "os": {"name": "windows"}}]
              },
              {
                "name": "org.lwjgl:lwjgl-platform:2.9.4",
                "natives": {"windows": "natives-windows"},
                "downloads": {
                  "classifiers": {"natives-windows": {"path": "org/lwjgl/lwjgl-platform/2.9.4/lwjgl-platform-2.9.4-natives-windows.jar"}}
                }
              },
              {
                "name": "com.cleanroommc:cleanroom:0.6.13-alpha",
                "downloads": {}
              }
            ]
            """.trimIndent(),
        )

        val resolved = LibraryResolver(windowsX64()).resolve(libraries, Path.of("D:/Test/libraries"))
        val classpathNames = resolved.classpath.map { it.fileName.toString() }
        val nativeNames = resolved.nativeJars.map { it.fileName.toString() }

        assertTrue("base-1.0.jar" in classpathNames)
        assertTrue("cleanroom-0.6.13-alpha.jar" in classpathNames)
        assertFalse("mac-only-1.0.jar" in classpathNames)
        assertTrue("lwjgl-3.4.1-natives-windows.jar" in nativeNames)
        assertTrue("lwjgl-platform-2.9.4-natives-windows.jar" in nativeNames)
        assertFalse("lwjgl-3.4.1-natives-windows-arm64.jar" in nativeNames)
        assertFalse("lwjgl-3.4.1-natives-windows-x86.jar" in nativeNames)
        assertEquals(2, nativeNames.size)
    }

    private fun parseLibraries(source: String): List<JsonObject> =
        (Json.parseToJsonElement(source) as JsonArray).map { it as JsonObject }

    private fun windowsX64() = LaunchEnvironment(
        osName = "windows",
        osVersion = "10.0",
        osArch = "x86_64",
        pathSeparator = ";",
        environment = emptyMap(),
        javaHome = null,
    )
}
