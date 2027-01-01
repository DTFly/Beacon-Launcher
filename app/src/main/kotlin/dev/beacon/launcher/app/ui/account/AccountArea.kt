package dev.beacon.launcher.app.ui.account

import androidx.compose.foundation.background
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconMetrics
import dev.beacon.launcher.app.ui.design.BeaconShapes
import dev.beacon.launcher.app.ui.component.beaconClickableSurface
import dev.beacon.launcher.core.model.account.AccountType
import java.nio.file.Path

internal data class HomeAccountOption(
    val id: String,
    val displayName: String,
    val type: AccountType,
    val skinUrl: String? = null,
)

@Composable
internal fun AccountArea(
    account: HomeAccountOption?,
    avatarCacheDirectory: Path?,
    resolveSkinUrl: (suspend (String) -> String?)? = null,
    onSkinResolved: (String, String) -> Unit = { _, _ -> },
    modifier: Modifier = Modifier,
    onClick: () -> Unit,
) {
    val interactionSource = remember { MutableInteractionSource() }

    Row(
        modifier = modifier
            .width(BeaconMetrics.AccountAreaWidth)
            .height(BeaconMetrics.BottomControlHeight)
            .beaconClickableSurface(
                interactionSource = interactionSource,
                normalColor = Color.Transparent,
                activeColor = BeaconColors.ControlHover,
                onClick = onClick,
            )
            .semantics { contentDescription = if (account == null) "添加账号" else "当前账号" }
            .padding(horizontal = 8.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        AccountAvatar(
            account = account,
            avatarCacheDirectory = avatarCacheDirectory,
            resolveSkinUrl = resolveSkinUrl,
            onSkinResolved = onSkinResolved,
        )
        Spacer(modifier = Modifier.width(12.dp))
        Column(modifier = Modifier.weight(1f)) {
            Text(
                text = account?.displayName ?: "添加账号",
                style = MaterialTheme.typography.bodyMedium,
                color = BeaconColors.TextPrimary,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            if (account != null) {
                Text(
                    text = account.type.loginMethodLabel(),
                    style = MaterialTheme.typography.bodySmall,
                    color = BeaconColors.TextSecondary,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
    }
}

@Composable
private fun AccountAvatar(
    account: HomeAccountOption?,
    avatarCacheDirectory: Path?,
    resolveSkinUrl: (suspend (String) -> String?)?,
    onSkinResolved: (String, String) -> Unit,
) {
    Box(
        modifier = Modifier
            .size(44.dp)
            .clip(BeaconShapes.Rounded),
        contentAlignment = Alignment.Center,
    ) {
        if (account == null) return@Box
        AccountFaceAvatar(
            account = account,
            avatarCacheDirectory = avatarCacheDirectory,
            resolveSkinUrl = resolveSkinUrl,
            onSkinResolved = onSkinResolved,
            modifier = Modifier.fillMaxSize(),
        )
    }
}

internal fun AccountType.loginMethodLabel(): String = when (this) {
    AccountType.MICROSOFT -> "微软登录"
    AccountType.OFFLINE -> "离线登录"
    AccountType.THIRD_PARTY -> "第三方登录"
}
