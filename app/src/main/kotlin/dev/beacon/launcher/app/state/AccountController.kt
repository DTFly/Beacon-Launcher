package dev.beacon.launcher.app.state

import dev.beacon.launcher.core.domain.account.AccountService
import dev.beacon.launcher.core.domain.account.MicrosoftLoginSession
import dev.beacon.launcher.core.domain.account.ThirdPartyLoginRequest
import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.account.AccountType
import dev.beacon.launcher.core.model.config.LauncherConfig
import dev.beacon.launcher.app.logging.LauncherLog
import java.util.logging.Level
import java.util.logging.Logger
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

data class AccountOperationState(
    val busy: Boolean = false,
    val microsoftSession: MicrosoftLoginSession? = null,
    val activeLoginType: AccountType? = null,
    val completedLoginType: AccountType? = null,
    val message: String? = null,
    val error: String? = null,
)

class AccountController(
    private val accountService: AccountService,
    private val currentConfig: () -> LauncherConfig?,
    private val updateConfig: (LauncherConfig) -> Unit,
    private val scope: CoroutineScope,
    private val launcherLog: LauncherLog? = null,
) {
    private val _state = MutableStateFlow(AccountOperationState())
    private var loginJob: Job? = null

    val state: StateFlow<AccountOperationState> = _state.asStateFlow()

    fun loginOffline(username: String) {
        startOperation(
            loginType = AccountType.OFFLINE,
            busyMessage = "正在添加离线账户…",
            successMessage = "离线账户已添加",
            failurePrefix = "离线登录失败",
        ) {
            addAccount(accountService.loginOffline(username.trim()))
        }
    }

    fun beginMicrosoftLogin() {
        if (_state.value.busy) return
        loginJob?.cancel()
        _state.value = AccountOperationState(
            busy = true,
            activeLoginType = AccountType.MICROSOFT,
            message = "正在获取微软登录代码…",
        )
        loginJob = scope.launch {
            try {
                val session = accountService.beginMicrosoftLogin()
                _state.value = AccountOperationState(
                    busy = true,
                    microsoftSession = session,
                    activeLoginType = AccountType.MICROSOFT,
                    message = "请在浏览器中输入代码并完成微软登录",
                )
                val account = accountService.completeMicrosoftLogin(session)
                addAccount(account)
                _state.value = AccountOperationState(
                    completedLoginType = AccountType.MICROSOFT,
                    message = "微软账户已添加",
                )
            } catch (cause: CancellationException) {
                throw cause
            } catch (cause: Exception) {
                fail("微软登录失败", cause)
            }
        }
    }

    fun cancelLogin() {
        val current = _state.value
        if (!current.busy || current.activeLoginType == null) return
        val job = loginJob
        if (job?.isActive != true) return
        job.cancel()
        loginJob = null
        _state.value = AccountOperationState(message = "已取消登录")
    }

    fun loginThirdParty(request: ThirdPartyLoginRequest) {
        val normalized = request.copy(
            server = request.server.trim(),
            email = request.email.trim(),
        )
        startOperation(
            loginType = AccountType.THIRD_PARTY,
            busyMessage = "正在验证第三方账户…",
            successMessage = "第三方账户已添加",
            failurePrefix = "第三方登录失败",
        ) {
            addAccount(accountService.loginThirdParty(normalized))
        }
    }

    fun selectAccount(account: AccountSummary) {
        if (_state.value.busy) return
        val config = currentConfig() ?: return
        updateConfig(
            config.copy(game = config.game.copy(selectedAccountId = account.id.value)),
        )
        _state.value = AccountOperationState(message = "已选择 ${account.displayName}")
    }

    fun removeAccount(account: AccountSummary) {
        startOperation(
            loginType = null,
            busyMessage = "正在移除账户…",
            successMessage = "账户已移除",
            failurePrefix = "移除账户失败",
        ) {
            accountService.remove(account)
            val config = currentConfig() ?: return@startOperation
            updateConfig(
                config.copy(
                    accounts = config.accounts.filterNot { it.id == account.id },
                    game = config.game.copy(
                        selectedAccountId = config.game.selectedAccountId.takeUnless {
                            it == account.id.value
                        },
                    ),
                ),
            )
            launcherLog?.info("已移除账户：${account.displayName}")
        }
    }

    fun clearFeedback() {
        if (!_state.value.busy) {
            _state.value = AccountOperationState()
        }
    }

    private fun startOperation(
        loginType: AccountType?,
        busyMessage: String,
        successMessage: String,
        failurePrefix: String,
        operation: suspend () -> Unit,
    ) {
        if (_state.value.busy) return
        loginJob?.cancel()
        _state.value = AccountOperationState(
            busy = true,
            activeLoginType = loginType,
            message = busyMessage,
        )
        loginJob = scope.launch {
            try {
                operation()
                _state.value = AccountOperationState(
                    completedLoginType = loginType,
                    message = successMessage,
                )
                launcherLog?.info("账户操作：$successMessage")
            } catch (cause: CancellationException) {
                throw cause
            } catch (cause: Exception) {
                fail(failurePrefix, cause)
            }
        }
    }

    private fun addAccount(account: AccountSummary) {
        val config = currentConfig() ?: error("配置尚未加载")
        val accounts = config.accounts.filterNot { it.id == account.id } + account
        updateConfig(
            config.copy(
                accounts = accounts,
                game = config.game.copy(selectedAccountId = account.id.value),
            ),
        )
    }

    private suspend fun fail(prefix: String, cause: Exception) {
        LOGGER.log(Level.WARNING, prefix, cause)
        launcherLog?.warning("$prefix：${cause.message ?: cause::class.java.simpleName}", cause)
        _state.value = AccountOperationState(
            error = "$prefix：${cause.message ?: "未知错误"}",
        )
    }

    private companion object {
        val LOGGER: Logger = Logger.getLogger(AccountController::class.java.name)
    }
}

