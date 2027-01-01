package dev.beacon.launcher.app.ui.account

import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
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
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.state.AccountOperationState
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconShapes
import dev.beacon.launcher.app.ui.component.BeaconButton
import dev.beacon.launcher.app.ui.component.BeaconButtonStyle
import dev.beacon.launcher.app.ui.component.beaconClickableSurface
import dev.beacon.launcher.core.domain.account.ThirdPartyLoginRequest
import dev.beacon.launcher.core.model.account.AccountSummary
import java.awt.Desktop
import java.awt.Toolkit
import java.awt.datatransfer.StringSelection
import java.net.URI

private enum class LoginMethod(val label: String) {
    MICROSOFT("微软"),
    OFFLINE("离线"),
    THIRD_PARTY("第三方"),
}

@Composable
internal fun AccountPanel(
    accounts: List<AccountSummary>,
    selectedAccountId: String?,
    operationState: AccountOperationState,
    onSelectAccount: (AccountSummary) -> Unit,
    onRemoveAccount: (AccountSummary) -> Unit,
    onOfflineLogin: (String) -> Unit,
    onMicrosoftLogin: () -> Unit,
    onCancelMicrosoftLogin: () -> Unit,
    onThirdPartyLogin: (ThirdPartyLoginRequest) -> Unit,
) {
    var method by remember { mutableStateOf(LoginMethod.OFFLINE) }
    var offlineName by remember { mutableStateOf("") }
    var server by remember { mutableStateOf("") }
    var email by remember { mutableStateOf("") }
    var password by remember { mutableStateOf("") }
    var pendingRemovalId by remember { mutableStateOf<String?>(null) }

    LaunchedEffect(accounts, pendingRemovalId) {
        if (accounts.none { it.id.value == pendingRemovalId }) {
            pendingRemovalId = null
        }
    }

    LaunchedEffect(operationState.microsoftSession?.userCode, operationState.microsoftSession?.verificationUri) {
        val session = operationState.microsoftSession ?: return@LaunchedEffect
        runCatching {
            Toolkit.getDefaultToolkit().systemClipboard.setContents(
                StringSelection(session.userCode),
                null,
            )
        }
        runCatching {
            if (Desktop.isDesktopSupported()) {
                Desktop.getDesktop().browse(URI(session.verificationUri))
            }
        }
    }

    Row(
        modifier = Modifier
            .fillMaxSize(),
        verticalAlignment = Alignment.Top,
    ) {
        Column(modifier = Modifier.width(420.dp)) {
            accounts.forEach { account ->
                val selected = account.id.value == selectedAccountId
                val pendingRemoval = account.id.value == pendingRemovalId
                val interactionSource = remember(account.id) { MutableInteractionSource() }
                val selectedColor = BeaconColors.Accent.copy(alpha = 0.10f)
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(52.dp)
                        .beaconClickableSurface(
                            interactionSource = interactionSource,
                            normalColor = if (selected) selectedColor else Color.Transparent,
                            activeColor = if (selected) selectedColor else BeaconColors.ControlHover,
                            enabled = !pendingRemoval,
                            onClick = { onSelectAccount(account) },
                        )
                        .padding(horizontal = 10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    if (pendingRemoval) {
                        Text(
                            text = "移除 ${account.displayName}？",
                            style = MaterialTheme.typography.bodyMedium,
                            color = BeaconColors.TextPrimary,
                            modifier = Modifier.weight(1f),
                            maxLines = 1,
                        )
                        BeaconButton(
                            onClick = { pendingRemovalId = null },
                            style = BeaconButtonStyle.QUIET,
                            enabled = !operationState.busy,
                        ) {
                            Text("取消")
                        }
                        BeaconButton(
                            onClick = {
                                pendingRemovalId = null
                                onRemoveAccount(account)
                            },
                            style = BeaconButtonStyle.DANGER,
                            enabled = !operationState.busy,
                        ) {
                            Text("确认移除")
                        }
                    } else {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = account.displayName,
                                style = MaterialTheme.typography.bodyMedium,
                                color = BeaconColors.TextPrimary,
                                maxLines = 1,
                            )
                            Text(
                                text = account.type.loginMethodLabel(),
                                style = MaterialTheme.typography.bodySmall,
                                color = BeaconColors.TextSecondary,
                                maxLines = 1,
                            )
                        }
                        BeaconButton(
                            onClick = { pendingRemovalId = account.id.value },
                            style = BeaconButtonStyle.QUIET,
                            enabled = !operationState.busy,
                            contentColor = BeaconColors.TextSecondary,
                        ) {
                            Text("移除")
                        }
                    }
                }
            }

            if (accounts.isNotEmpty()) Spacer(modifier = Modifier.height(8.dp))

            Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
            LoginMethod.entries.forEach { item ->
                BeaconButton(
                    onClick = { method = item },
                    style = BeaconButtonStyle.QUIET,
                    contentColor = if (method == item) BeaconColors.Accent else BeaconColors.TextSecondary,
                ) {
                    Text(
                        text = item.label,
                        fontWeight = if (method == item) FontWeight.Medium else FontWeight.Normal,
                    )
                }
            }
            }

            when (method) {
            LoginMethod.MICROSOFT -> {
                val session = operationState.microsoftSession
                if (session != null) {
                    Text(
                        text = session.userCode,
                        style = MaterialTheme.typography.titleMedium,
                        color = BeaconColors.TextPrimary,
                        fontWeight = FontWeight.SemiBold,
                    )
                    Text(
                        text = session.verificationUri,
                        style = MaterialTheme.typography.bodySmall,
                        color = BeaconColors.TextSecondary,
                    )
                    BeaconButton(
                        onClick = onCancelMicrosoftLogin,
                        style = BeaconButtonStyle.OUTLINED,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text("取消登录")
                    }
                } else {
                    BeaconButton(
                        onClick = onMicrosoftLogin,
                        style = BeaconButtonStyle.OUTLINED,
                        enabled = !operationState.busy,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text("开始微软登录")
                    }
                }
            }

            LoginMethod.OFFLINE -> {
                OutlinedTextField(
                    value = offlineName,
                    onValueChange = { offlineName = it },
                    label = { Text("离线用户名") },
                    singleLine = true,
                    shape = BeaconShapes.Rounded,
                    modifier = Modifier.fillMaxWidth(),
                )
                Spacer(modifier = Modifier.height(8.dp))
                BeaconButton(
                    onClick = { onOfflineLogin(offlineName) },
                    style = BeaconButtonStyle.OUTLINED,
                    enabled = !operationState.busy && offlineName.isNotBlank(),
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text("离线登录")
                }
            }

            LoginMethod.THIRD_PARTY -> {
                OutlinedTextField(
                    value = server,
                    onValueChange = { server = it },
                    label = { Text("认证服务器") },
                    singleLine = true,
                    shape = BeaconShapes.Rounded,
                    modifier = Modifier.fillMaxWidth(),
                )
                Spacer(modifier = Modifier.height(6.dp))
                OutlinedTextField(
                    value = email,
                    onValueChange = { email = it },
                    label = { Text("邮箱") },
                    singleLine = true,
                    shape = BeaconShapes.Rounded,
                    modifier = Modifier.fillMaxWidth(),
                )
                Spacer(modifier = Modifier.height(6.dp))
                OutlinedTextField(
                    value = password,
                    onValueChange = { password = it },
                    label = { Text("密码") },
                    singleLine = true,
                    visualTransformation = PasswordVisualTransformation(),
                    shape = BeaconShapes.Rounded,
                    modifier = Modifier.fillMaxWidth(),
                )
                Spacer(modifier = Modifier.height(8.dp))
                BeaconButton(
                    onClick = {
                        onThirdPartyLogin(
                            ThirdPartyLoginRequest(
                                server = server,
                                email = email,
                                password = password,
                            ),
                        )
                    },
                    style = BeaconButtonStyle.OUTLINED,
                    enabled = !operationState.busy &&
                        server.isNotBlank() && email.isNotBlank() && password.isNotEmpty(),
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text("第三方登录")
                }
            }
            }

            operationState.message?.let { message ->
            Spacer(modifier = Modifier.height(8.dp))
            Text(
                text = message,
                style = MaterialTheme.typography.bodySmall,
                color = BeaconColors.TextSecondary,
            )
            }
            operationState.error?.let { error ->
            Spacer(modifier = Modifier.height(8.dp))
            Text(
                text = error,
                style = MaterialTheme.typography.bodySmall,
                color = BeaconColors.CloseHover,
            )
            }
        }

    }
}
