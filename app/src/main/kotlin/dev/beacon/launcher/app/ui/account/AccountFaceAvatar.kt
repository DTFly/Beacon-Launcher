package dev.beacon.launcher.app.ui.account

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.FilterQuality
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import java.nio.file.Path

@Composable
internal fun AccountFaceAvatar(
    account: HomeAccountOption,
    avatarCacheDirectory: Path?,
    resolveSkinUrl: (suspend (String) -> String?)?,
    onSkinResolved: (String, String) -> Unit,
    modifier: Modifier = Modifier,
) {
    var bitmap by remember(account.id, account.skinUrl) { mutableStateOf<ImageBitmap?>(null) }
    LaunchedEffect(account.id, account.skinUrl, avatarCacheDirectory) {
        val skinUrl = account.skinUrl
        if (skinUrl == null) {
            val resolved = resolveSkinUrl?.invoke(account.id)
            if (resolved != null) {
                onSkinResolved(account.id, resolved)
            }
            return@LaunchedEffect
        }
        bitmap = avatarCacheDirectory?.let { directory ->
            loadSkinAvatar(
                accountId = account.id,
                skinUrl = skinUrl,
                cacheDirectory = directory,
            )
        }
    }

    Box(modifier = modifier, contentAlignment = Alignment.Center) {
        FlatSkinFace(bitmap = bitmap)
    }
}

@Composable
private fun FlatSkinFace(bitmap: ImageBitmap?) {
    Canvas(modifier = Modifier.fillMaxSize()) {
        val image = bitmap ?: return@Canvas
        drawImage(
            image = image,
            srcOffset = IntOffset(8, 8),
            srcSize = IntSize(8, 8),
            dstOffset = IntOffset.Zero,
            dstSize = IntSize(size.width.toInt(), size.height.toInt()),
            filterQuality = FilterQuality.None,
        )
        if (image.width >= 48 && image.height >= 16) {
            drawImage(
                image = image,
                srcOffset = IntOffset(40, 8),
                srcSize = IntSize(8, 8),
                dstOffset = IntOffset.Zero,
                dstSize = IntSize(size.width.toInt(), size.height.toInt()),
                filterQuality = FilterQuality.None,
            )
        }
    }
}
