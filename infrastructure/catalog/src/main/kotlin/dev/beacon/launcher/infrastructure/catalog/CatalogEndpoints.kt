package dev.beacon.launcher.infrastructure.catalog

data class CatalogEndpoints(
    val modrinthApi: String = "https://api.modrinth.com/v2",
    val modrinthMirrorApi: String = "https://mod.mcimirror.top/modrinth/v2",
    val curseForgeApi: String = "https://api.curseforge.com/v1",
    val curseForgeMirrorApi: String = "https://mod.mcimirror.top/curseforge/v1",
    val bmclapi: String = "https://bmclapi2.bangbang93.com",
    val mojangManifest: String = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json",
    val fabricMeta: String = "https://meta.fabricmc.net/v2",
    val fabricMaven: String = "https://maven.fabricmc.net",
    val quiltMeta: String = "https://meta.quiltmc.org/v3",
) {
    val modrinthDownloadMirror: String = "https://mod.mcimirror.top"
    val curseForgeDownloadMirror: String = "https://mod.mcimirror.top"
}
