package dev.beacon.launcher.infrastructure.launch

fun minecraftDownloadSources(originalUrl: String): List<String> {
    val mirror = MIRROR_RULES.firstNotNullOfOrNull { rule ->
        originalUrl.takeIf { it.startsWith(rule.officialPrefix) }?.let { url ->
            rule.mirrorPrefix + url.removePrefix(rule.officialPrefix)
        }
    }
    return listOfNotNull(mirror, originalUrl).distinct()
}

private data class MirrorRule(
    val officialPrefix: String,
    val mirrorPrefix: String,
)

private const val BMCLAPI_ROOT = "https://bmclapi2.bangbang93.com/"

private val MIRROR_RULES = listOf(
    MirrorRule(
        officialPrefix = "https://resources.download.minecraft.net/",
        mirrorPrefix = "${BMCLAPI_ROOT}assets/",
    ),
    MirrorRule(
        officialPrefix = "https://libraries.minecraft.net/",
        mirrorPrefix = "${BMCLAPI_ROOT}maven/",
    ),
    MirrorRule(
        officialPrefix = "https://piston-data.mojang.com/",
        mirrorPrefix = BMCLAPI_ROOT,
    ),
    MirrorRule(
        officialPrefix = "https://piston-meta.mojang.com/",
        mirrorPrefix = BMCLAPI_ROOT,
    ),
    MirrorRule(
        officialPrefix = "https://launchermeta.mojang.com/",
        mirrorPrefix = BMCLAPI_ROOT,
    ),
    MirrorRule(
        officialPrefix = "https://maven.minecraftforge.net/",
        mirrorPrefix = "${BMCLAPI_ROOT}maven/",
    ),
    MirrorRule(
        officialPrefix = "https://files.minecraftforge.net/maven/",
        mirrorPrefix = "${BMCLAPI_ROOT}maven/",
    ),
    MirrorRule(
        officialPrefix = "https://maven.neoforged.net/releases/",
        mirrorPrefix = "${BMCLAPI_ROOT}maven/",
    ),
)
