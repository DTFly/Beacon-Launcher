package dev.beacon.launcher.app.ui.pages

import androidx.compose.foundation.background
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.state.CatalogDownloadState
import dev.beacon.launcher.app.state.CatalogSearchState
import dev.beacon.launcher.app.ui.component.BeaconButton
import dev.beacon.launcher.app.ui.component.BeaconButtonStyle
import dev.beacon.launcher.app.ui.component.BeaconCard
import dev.beacon.launcher.app.ui.component.BeaconScrollArea
import dev.beacon.launcher.app.ui.component.BeaconSelectMenu
import dev.beacon.launcher.app.ui.component.BeaconSelectOption
import dev.beacon.launcher.app.ui.component.BeaconTextField
import dev.beacon.launcher.app.ui.component.SectionNavigationCard
import dev.beacon.launcher.app.ui.component.SectionNavigationItem
import dev.beacon.launcher.app.ui.component.beaconClickableSurface
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconMetrics
import dev.beacon.launcher.app.ui.design.BeaconShapes
import dev.beacon.launcher.core.model.catalog.CatalogCategory
import dev.beacon.launcher.core.model.catalog.CatalogDownloadPhase
import dev.beacon.launcher.core.model.catalog.CatalogDownloadProgress
import dev.beacon.launcher.core.model.catalog.CatalogEntry
import dev.beacon.launcher.core.model.catalog.CatalogEntryKind
import dev.beacon.launcher.core.model.catalog.CatalogLoader
import dev.beacon.launcher.core.model.catalog.CatalogOrigin
import dev.beacon.launcher.core.model.catalog.CatalogQuery
import dev.beacon.launcher.core.model.catalog.CatalogSource
import dev.beacon.launcher.core.model.version.VersionLoader
import dev.beacon.launcher.core.model.version.VersionSummary
import dev.beacon.launcher.library.common.format.DisplayFormats

private enum class DownloadSection(
    val category: CatalogCategory,
    val label: String,
    val icon: String,
    val dividerBefore: Boolean = false,
) {
    VANILLA(CatalogCategory.VANILLA, "原版", "vanilla.svg"),
    MOD(CatalogCategory.MOD, "模组", "mods.svg", dividerBefore = true),
    MODPACK(CatalogCategory.MODPACK, "整合包", "modpack.svg"),
    RESOURCE_PACK(CatalogCategory.RESOURCE_PACK, "资源包", "resourcepack.svg"),
    SHADER_PACK(CatalogCategory.SHADER_PACK, "光影包", "shader.svg"),
    DATA_PACK(CatalogCategory.DATA_PACK, "数据包", "datapack.svg"),
    MAP(CatalogCategory.MAP, "地图", "map.svg"),
}

@Composable
internal fun DownloadsPage(
    selectedInstance: VersionSummary?,
    environmentReady: Boolean,
    searchState: CatalogSearchState,
    downloadState: CatalogDownloadState,
    onSearch: (CatalogQuery) -> Unit,
    onDownload: (CatalogEntry) -> Unit,
    onCancelDownload: () -> Unit,
    onDismissDownload: () -> Unit,
) {
    var section by remember {
        mutableStateOf(
            DownloadSection.entries.firstOrNull { it.category == searchState.query?.category }
                ?: DownloadSection.VANILLA,
        )
    }
    var source by remember { mutableStateOf(searchState.query?.source ?: CatalogSource.AUTO) }
    var loader by remember { mutableStateOf(searchState.query?.loader ?: CatalogLoader.VANILLA) }
    var searchText by remember { mutableStateOf(searchState.query?.text.orEmpty()) }
    val navigationItems = remember {
        DownloadSection.entries.map { item ->
            SectionNavigationItem(
                value = item,
                label = item.label,
                icon = item.icon,
                dividerBefore = item.dividerBefore,
            )
        }
    }
    val selectedContentLoader = remember(selectedInstance?.loaders) {
        selectedInstance?.loaders.orEmpty().mapNotNull { selected ->
            when (selected) {
                VersionLoader.FORGE -> CatalogLoader.FORGE
                VersionLoader.NEOFORGE -> CatalogLoader.NEOFORGE
                VersionLoader.FABRIC -> CatalogLoader.FABRIC
                VersionLoader.QUILT -> CatalogLoader.QUILT
                else -> null
            }
        }.firstOrNull()
    }

    fun query(): CatalogQuery = CatalogQuery(
        category = section.category,
        source = if (section == DownloadSection.VANILLA) CatalogSource.AUTO else source,
        text = searchText.trim(),
        minecraftVersion = selectedInstance?.minecraftVersion
            ?: selectedInstance?.inheritsFrom?.value,
        loader = if (section == DownloadSection.VANILLA) loader else selectedContentLoader,
    )

    LaunchedEffect(section, source, loader, selectedInstance?.folderName, selectedInstance?.minecraftVersion) {
        val nextQuery = query()
        if (searchState.query != nextQuery) {
            onSearch(nextQuery)
        }
    }

    Row(
        modifier = Modifier
            .fillMaxSize()
            .padding(vertical = 8.dp),
        verticalAlignment = Alignment.Top,
    ) {
        SectionNavigationCard(
            items = navigationItems,
            selected = section,
            onSelected = { selected ->
                section = selected
                if (selected == DownloadSection.VANILLA) {
                    loader = CatalogLoader.VANILLA
                } else {
                    source = CatalogSource.AUTO
                }
            },
        )
        Spacer(modifier = Modifier.width(16.dp))
        BeaconCard(
            modifier = Modifier
                .weight(1f)
                .fillMaxHeight(),
            contentPadding = PaddingValues(16.dp),
        ) {
            Column(modifier = Modifier.fillMaxSize()) {
                CatalogToolbar(
                    section = section,
                    searchText = searchText,
                    source = source,
                    loader = loader,
                    onSearchTextChanged = { searchText = it },
                    onSourceChanged = { source = it },
                    onLoaderChanged = { loader = it },
                    onSearch = { onSearch(query()) },
                )
                Spacer(modifier = Modifier.height(10.dp))
                CatalogStatusStrip(
                    category = section.category,
                    loader = loader,
                    selectedInstance = selectedInstance,
                    environmentReady = environmentReady,
                    downloadState = downloadState,
                    onCancelDownload = onCancelDownload,
                    onDismissDownload = onDismissDownload,
                )
                Spacer(modifier = Modifier.height(6.dp))
                CatalogResults(
                    category = section.category,
                    selectedInstance = selectedInstance,
                    environmentReady = environmentReady,
                    searchState = searchState,
                    downloadActive = downloadState is CatalogDownloadState.Running,
                    onDownload = onDownload,
                    modifier = Modifier.weight(1f),
                )
            }
        }
    }
}

@Composable
private fun CatalogToolbar(
    section: DownloadSection,
    searchText: String,
    source: CatalogSource,
    loader: CatalogLoader,
    onSearchTextChanged: (String) -> Unit,
    onSourceChanged: (CatalogSource) -> Unit,
    onLoaderChanged: (CatalogLoader) -> Unit,
    onSearch: () -> Unit,
) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        BeaconTextField(
            value = searchText,
            onValueChange = onSearchTextChanged,
            label = { Text("搜索") },
            modifier = Modifier.weight(1f),
        )
        Spacer(modifier = Modifier.width(8.dp))
        if (section == DownloadSection.VANILLA) {
            BeaconSelectMenu(
                options = LOADER_OPTIONS,
                selected = loader,
                onSelected = onLoaderChanged,
                modifier = Modifier.width(156.dp),
            )
        } else {
            BeaconSelectMenu(
                options = SOURCE_OPTIONS,
                selected = source,
                onSelected = onSourceChanged,
                modifier = Modifier.width(156.dp),
            )
        }
        Spacer(modifier = Modifier.width(8.dp))
        BeaconButton(
            onClick = onSearch,
            style = BeaconButtonStyle.PRIMARY,
            modifier = Modifier
                .width(88.dp)
                .height(BeaconMetrics.InputHeight),
        ) {
            Text("搜索")
        }
    }
}

@Composable
private fun CatalogStatusStrip(
    category: CatalogCategory,
    loader: CatalogLoader,
    selectedInstance: VersionSummary?,
    environmentReady: Boolean,
    downloadState: CatalogDownloadState,
    onCancelDownload: () -> Unit,
    onDismissDownload: () -> Unit,
) {
    Box(
        modifier = Modifier
            .fillMaxWidth()
            .height(56.dp),
    ) {
        when (downloadState) {
            CatalogDownloadState.Idle -> {
                Column(
                    modifier = Modifier
                        .align(Alignment.CenterStart)
                        .padding(horizontal = 2.dp),
                ) {
                    Text(
                        text = when {
                            !environmentReady -> "Minecraft 目录不可用"
                            category == CatalogCategory.VANILLA && loader == CatalogLoader.VANILLA ->
                                "下载到 .minecraft"
                            selectedInstance == null -> "先选择实例"
                            else -> "下载到 ${selectedInstance.displayName}"
                        },
                        style = MaterialTheme.typography.bodyMedium,
                        color = BeaconColors.TextPrimary,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    selectedInstance?.let { instance ->
                        val detail = listOfNotNull(
                            instance.minecraftVersion ?: instance.inheritsFrom?.value,
                            instance.loaders.joinToString(" + ") { loaderLabel(it) },
                        ).filter(String::isNotBlank).joinToString(" · ")
                        if (detail.isNotBlank()) {
                            Text(
                                text = detail,
                                style = MaterialTheme.typography.bodySmall,
                                color = BeaconColors.TextSecondary,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                    }
                }
            }

            is CatalogDownloadState.Running -> {
                Column(
                    modifier = Modifier
                        .align(Alignment.CenterStart)
                        .padding(end = 112.dp),
                ) {
                    Text(
                        text = downloadState.progress.currentItem ?: downloadState.title,
                        style = MaterialTheme.typography.bodyMedium,
                        color = BeaconColors.TextPrimary,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    Text(
                        text = downloadState.progress.summary(),
                        style = MaterialTheme.typography.bodySmall,
                        color = BeaconColors.TextSecondary,
                        maxLines = 1,
                    )
                }
                val fraction = downloadState.progress.fraction()
                if (fraction != null) {
                    Box(
                        modifier = Modifier
                            .align(Alignment.BottomStart)
                            .fillMaxWidth()
                            .height(4.dp)
                            .background(BeaconColors.ControlHover, BeaconShapes.Rounded),
                    ) {
                        Box(
                            modifier = Modifier
                                .fillMaxWidth(fraction.coerceIn(0f, 1f))
                                .fillMaxHeight()
                                .background(BeaconColors.Accent, BeaconShapes.Rounded),
                        )
                    }
                }
                BeaconButton(
                    onClick = onCancelDownload,
                    style = BeaconButtonStyle.QUIET,
                    modifier = Modifier
                        .align(Alignment.CenterEnd)
                        .width(100.dp),
                ) {
                    Text("取消下载")
                }
            }

            is CatalogDownloadState.Completed -> {
                Column(
                    modifier = Modifier
                        .align(Alignment.CenterStart)
                        .padding(end = 80.dp),
                ) {
                    Text(
                        text = "已下载 ${downloadState.result.title}",
                        style = MaterialTheme.typography.bodyMedium,
                        color = BeaconColors.TextPrimary,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    Text(
                        text = downloadState.result.destination,
                        style = MaterialTheme.typography.bodySmall,
                        color = BeaconColors.TextSecondary,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
                BeaconButton(
                    onClick = onDismissDownload,
                    style = BeaconButtonStyle.QUIET,
                    modifier = Modifier
                        .align(Alignment.CenterEnd)
                        .width(68.dp),
                ) {
                    Text("收起")
                }
            }

            is CatalogDownloadState.Failed -> {
                Text(
                    text = downloadState.message,
                    style = MaterialTheme.typography.bodySmall,
                    color = BeaconColors.CloseHover,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier
                        .align(Alignment.CenterStart)
                        .padding(end = 80.dp),
                )
                BeaconButton(
                    onClick = onDismissDownload,
                    style = BeaconButtonStyle.QUIET,
                    modifier = Modifier
                        .align(Alignment.CenterEnd)
                        .width(68.dp),
                ) {
                    Text("收起")
                }
            }
        }
    }
}

@Composable
private fun CatalogResults(
    category: CatalogCategory,
    selectedInstance: VersionSummary?,
    environmentReady: Boolean,
    searchState: CatalogSearchState,
    downloadActive: Boolean,
    onDownload: (CatalogEntry) -> Unit,
    modifier: Modifier = Modifier,
) {
    Box(modifier = modifier.fillMaxWidth()) {
        when {
            searchState.loading -> CatalogSkeleton()
            searchState.error != null -> CatalogMessage(searchState.error)
            searchState.entries.isEmpty() -> CatalogMessage(
                searchState.notices.firstOrNull() ?: "没有找到匹配内容",
            )
            else -> BeaconScrollArea(modifier = Modifier.fillMaxSize()) {
                searchState.entries.forEachIndexed { index, entry ->
                    CatalogRow(
                        entry = entry,
                        enabled = !downloadActive && canDownload(
                            category = category,
                            entry = entry,
                            selectedInstance = selectedInstance,
                            environmentReady = environmentReady,
                        ),
                        onClick = { onDownload(entry) },
                    )
                    if (index != searchState.entries.lastIndex) {
                        Spacer(modifier = Modifier.height(6.dp))
                    }
                }
            }
        }
    }
}

@Composable
private fun CatalogSkeleton() {
    Column(modifier = Modifier.fillMaxSize()) {
        repeat(6) { index ->
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .height(72.dp)
                    .padding(horizontal = 12.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    SkeletonBar(widthFraction = if (index % 2 == 0) 0.58f else 0.48f, height = 14.dp)
                    Spacer(modifier = Modifier.height(8.dp))
                    SkeletonBar(widthFraction = 0.72f, height = 10.dp)
                    Spacer(modifier = Modifier.height(8.dp))
                    SkeletonBar(widthFraction = 0.42f, height = 10.dp)
                }
                Box(
                    modifier = Modifier
                        .width(84.dp)
                        .height(BeaconMetrics.InputHeight)
                        .background(BeaconColors.ControlHover, BeaconShapes.Rounded),
                )
            }
            if (index != 5) Spacer(modifier = Modifier.height(6.dp))
        }
    }
}

@Composable
private fun SkeletonBar(widthFraction: Float, height: androidx.compose.ui.unit.Dp) {
    Box(
        modifier = Modifier
            .fillMaxWidth(widthFraction)
            .height(height)
            .background(BeaconColors.ControlHover, BeaconShapes.Rounded),
    )
}

@Composable
private fun CatalogMessage(message: String) {
    Box(
        modifier = Modifier.fillMaxSize(),
        contentAlignment = Alignment.Center,
    ) {
        Text(
            text = message,
            style = MaterialTheme.typography.bodyMedium,
            color = BeaconColors.TextSecondary,
        )
    }
}

@Composable
private fun CatalogRow(
    entry: CatalogEntry,
    enabled: Boolean,
    onClick: () -> Unit,
) {
    val interactionSource = remember(entry.id) { MutableInteractionSource() }
    val metadata = buildList {
        add(entry.origin.displayName())
        entry.author?.takeIf(String::isNotBlank)?.let(::add)
        entry.downloadCount?.let { add("${DisplayFormats.integer(it)} 次下载") }
        if (entry.kind == CatalogEntryKind.GAME_VERSION) {
            DisplayFormats.dateTime(entry.updatedAt)?.let(::add)
        }
    }.joinToString(" · ")
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .height(72.dp)
            .beaconClickableSurface(
                interactionSource = interactionSource,
                normalColor = Color.Transparent,
                activeColor = BeaconColors.ControlHover,
                enabled = enabled,
                onClick = onClick,
            )
            .padding(horizontal = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(modifier = Modifier.weight(1f)) {
            Text(
                text = entry.title,
                style = MaterialTheme.typography.bodyMedium,
                color = BeaconColors.TextPrimary,
                fontWeight = FontWeight.Medium,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            entry.subtitle?.takeIf(String::isNotBlank)?.let { subtitle ->
                Text(
                    text = subtitle,
                    style = MaterialTheme.typography.bodySmall,
                    color = BeaconColors.TextSecondary,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            Text(
                text = metadata,
                style = MaterialTheme.typography.bodySmall,
                color = BeaconColors.TextSecondary,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
        Spacer(modifier = Modifier.width(12.dp))
        BeaconButton(
            onClick = onClick,
            style = BeaconButtonStyle.OUTLINED,
            enabled = enabled,
            modifier = Modifier.width(84.dp),
        ) {
            Text(
                text = if (entry.kind == CatalogEntryKind.LOADER) "安装" else "下载",
            )
        }
    }
}

private fun canDownload(
    category: CatalogCategory,
    entry: CatalogEntry,
    selectedInstance: VersionSummary?,
    environmentReady: Boolean,
): Boolean {
    if (!environmentReady) return false
    if (category != CatalogCategory.VANILLA) return selectedInstance != null
    return entry.kind == CatalogEntryKind.GAME_VERSION || entry.gameVersions.isNotEmpty()
}

private fun CatalogDownloadProgress.summary(): String = when (phase) {
    CatalogDownloadPhase.PREPARING -> "准备下载"
    CatalogDownloadPhase.DOWNLOADING -> if (totalFiles > 0) {
        "已完成 $completedFiles / $totalFiles"
    } else {
        "正在下载"
    }
    CatalogDownloadPhase.EXTRACTING -> "正在解压"
    CatalogDownloadPhase.COMPLETED -> "已完成"
}

private fun CatalogDownloadProgress.fraction(): Float? = when {
    phase == CatalogDownloadPhase.COMPLETED -> 1f
    totalFiles > 0 -> completedFiles.toFloat() / totalFiles
    totalBytes > 0 -> completedBytes.toFloat() / totalBytes
    else -> null
}

private fun CatalogOrigin.displayName(): String = when (this) {
    CatalogOrigin.BMCLAPI -> "BMCLAPI"
    CatalogOrigin.MOJANG -> "Mojang"
    CatalogOrigin.MODRINTH -> "Modrinth"
    CatalogOrigin.CURSEFORGE -> "CurseForge"
    CatalogOrigin.MCIM_MODRINTH, CatalogOrigin.MCIM_CURSEFORGE -> "MCIM 镜像"
    CatalogOrigin.FABRIC -> "Fabric"
    CatalogOrigin.QUILT -> "Quilt"
}

private fun loaderLabel(loader: VersionLoader): String = when (loader) {
    VersionLoader.VANILLA -> "原版"
    VersionLoader.FORGE -> "Forge"
    VersionLoader.NEOFORGE -> "NeoForge"
    VersionLoader.FABRIC -> "Fabric"
    VersionLoader.QUILT -> "Quilt"
    VersionLoader.OPTIFINE -> "OptiFine"
    VersionLoader.LITELOADER -> "LiteLoader"
    VersionLoader.CLEANROOM -> "Cleanroom"
    VersionLoader.UNKNOWN -> "未知"
}

private val LOADER_OPTIONS = listOf(
    BeaconSelectOption(CatalogLoader.VANILLA, "原版"),
    BeaconSelectOption(CatalogLoader.FORGE, "Forge"),
    BeaconSelectOption(CatalogLoader.NEOFORGE, "NeoForge"),
    BeaconSelectOption(CatalogLoader.FABRIC, "Fabric"),
    BeaconSelectOption(CatalogLoader.QUILT, "Quilt"),
)

private val SOURCE_OPTIONS = listOf(
    BeaconSelectOption(CatalogSource.AUTO, "自动选择"),
    BeaconSelectOption(CatalogSource.MODRINTH, "Modrinth"),
    BeaconSelectOption(CatalogSource.CURSEFORGE, "CurseForge"),
    BeaconSelectOption(CatalogSource.MCIM, "MCIM 镜像"),
)
