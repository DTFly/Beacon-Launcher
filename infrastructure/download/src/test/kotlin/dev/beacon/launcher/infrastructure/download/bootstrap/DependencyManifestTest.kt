package dev.beacon.launcher.infrastructure.download.bootstrap

import java.nio.file.Files
import java.nio.file.Path
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

class DependencyManifestTest {
    @TempDir
    lateinit var temporaryDirectory: Path

    @Test
    fun `parses optional repository source and defaults legacy entries to central`() {
        val manifest = temporaryDirectory.resolve("dependencies.tsv")
        val legacyHash = "a".repeat(64)
        val googleHash = "b".repeat(64)
        Files.writeString(
            manifest,
            """
            legacy.jar	$legacyHash	com/example/legacy.jar
            androidx.jar	$googleHash	androidx/example/1.0/example-1.0.jar	google
            """.trimIndent(),
        )

        val entries = DependencyManifest.load(manifest)

        assertEquals(2, entries.size)
        assertEquals(DependencyRepository.CENTRAL, entries[0].repository)
        assertEquals(DependencyRepository.GOOGLE, entries[1].repository)
    }
}
