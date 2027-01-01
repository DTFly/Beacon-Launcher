package dev.beacon.launcher.app.ui.component

import androidx.compose.foundation.Image
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.loadSvgPainter

private object SvgResourceLoader

@Suppress("DEPRECATION")
@Composable
internal fun SvgIcon(
    name: String,
    tint: Color,
    modifier: Modifier = Modifier,
    contentDescription: String? = null,
) {
    SvgImage(
        name = name,
        modifier = modifier,
        contentDescription = contentDescription,
        colorFilter = ColorFilter.tint(tint),
    )
}

@Suppress("DEPRECATION")
@Composable
internal fun SvgImage(
    name: String,
    modifier: Modifier = Modifier,
    contentDescription: String? = null,
    colorFilter: ColorFilter? = null,
) {
    val density = LocalDensity.current
    val painter = remember(name, density.density) {
        val stream = requireNotNull(
            SvgResourceLoader::class.java.getResourceAsStream("/icons/$name"),
        ) {
            "Missing SVG icon: $name"
        }
        stream.use { loadSvgPainter(it, density) }
    }
    Image(
        painter = painter,
        contentDescription = contentDescription,
        modifier = modifier,
        colorFilter = colorFilter,
        contentScale = ContentScale.Fit,
    )
}
