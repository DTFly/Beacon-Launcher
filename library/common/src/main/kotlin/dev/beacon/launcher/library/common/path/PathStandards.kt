package dev.beacon.launcher.library.common.path

import java.nio.file.Path

object PathStandards {
    fun normalize(path: Path): Path = path.toAbsolutePath().normalize()

    fun resolve(path: Path, baseDirectory: Path): Path =
        normalize(if (path.isAbsolute) path else normalize(baseDirectory).resolve(path))

    fun resolve(rawPath: String, baseDirectory: Path): Path = resolve(Path.of(rawPath), baseDirectory)

    fun display(path: Path): String = normalize(path).toString()

    fun display(rawPath: String): String = display(Path.of(rawPath))
}
