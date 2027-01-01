package dev.beacon.launcher.infrastructure.catalog

import dev.beacon.launcher.core.model.catalog.CatalogCategory
import dev.beacon.launcher.core.model.catalog.CatalogLoader

internal fun CatalogCategory.modrinthProjectType(): String? = when (this) {
    CatalogCategory.MOD -> "mod"
    CatalogCategory.MODPACK -> "modpack"
    CatalogCategory.RESOURCE_PACK -> "resourcepack"
    CatalogCategory.SHADER_PACK -> "shader"
    CatalogCategory.DATA_PACK -> "datapack"
    CatalogCategory.VANILLA, CatalogCategory.MAP -> null
}

internal fun CatalogCategory.curseForgeClassId(): Int = when (this) {
    CatalogCategory.MOD -> 6
    CatalogCategory.MODPACK -> 4471
    CatalogCategory.RESOURCE_PACK -> 12
    CatalogCategory.SHADER_PACK -> 6552
    CatalogCategory.DATA_PACK -> 6945
    CatalogCategory.MAP -> 17
    CatalogCategory.VANILLA -> error("原版版本不属于 CurseForge 内容分类")
}

internal fun CatalogLoader.modrinthName(): String? = when (this) {
    CatalogLoader.VANILLA -> null
    CatalogLoader.FORGE -> "forge"
    CatalogLoader.NEOFORGE -> "neoforge"
    CatalogLoader.FABRIC -> "fabric"
    CatalogLoader.QUILT -> "quilt"
}

internal fun CatalogLoader.curseForgeType(): Int? = when (this) {
    CatalogLoader.VANILLA -> null
    CatalogLoader.FORGE -> 1
    CatalogLoader.NEOFORGE -> 6
    CatalogLoader.FABRIC -> 4
    CatalogLoader.QUILT -> 5
}

internal fun catalogLoaderFromModrinth(value: String): CatalogLoader? = when (value.lowercase()) {
    "forge" -> CatalogLoader.FORGE
    "neoforge" -> CatalogLoader.NEOFORGE
    "fabric" -> CatalogLoader.FABRIC
    "quilt" -> CatalogLoader.QUILT
    else -> null
}

internal fun catalogLoaderFromCurseForge(value: Int): CatalogLoader? = when (value) {
    1 -> CatalogLoader.FORGE
    4 -> CatalogLoader.FABRIC
    5 -> CatalogLoader.QUILT
    6 -> CatalogLoader.NEOFORGE
    else -> null
}
