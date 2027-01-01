package dev.beacon.launcher.app

import androidx.compose.runtime.remember
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.awt.ComposeWindow
import androidx.compose.ui.awt.SwingWindow
import androidx.compose.ui.window.application
import dev.beacon.launcher.app.startup.PortableDataLayout
import dev.beacon.launcher.app.startup.StartupOptionsResolver
import dev.beacon.launcher.app.startup.WindowsSingleInstanceGuard
import dev.beacon.launcher.app.runtime.LauncherRuntime
import dev.beacon.launcher.app.ui.BeaconApp
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconTheme
import dev.beacon.launcher.app.window.WindowDisplay
import dev.beacon.launcher.app.window.WindowGeometry
import dev.beacon.launcher.app.window.WindowMetrics
import dev.beacon.launcher.app.window.WindowShellConfigStore
import dev.beacon.launcher.app.window.WindowShellLifecycle
import dev.beacon.launcher.app.window.WindowsNativeWindowChrome
import dev.beacon.launcher.core.model.config.MIN_WINDOW_HEIGHT
import dev.beacon.launcher.core.model.config.MIN_WINDOW_WIDTH
import dev.beacon.launcher.infrastructure.configuration.SplitLauncherConfigFile
import java.awt.Dimension
import java.awt.Rectangle
import java.awt.Color as AwtColor
import javax.swing.WindowConstants
import kotlin.system.exitProcess

fun main(args: Array<String>) {
    val instanceGuard = try {
        WindowsSingleInstanceGuard.tryAcquire()
    } catch (cause: Exception) {
        System.err.println("Beacon Launcher failed to start: ${cause.message ?: cause::class.java.simpleName}")
        exitProcess(1)
    }
    if (instanceGuard == null) {
        WindowsSingleInstanceGuard.activateExistingWindow()
        exitProcess(0)
    }

    var exitCode = 0
    try {
        configureComposeRendering()
        instanceGuard.use {
            val options = StartupOptionsResolver.resolve(args)
            PortableDataLayout.prepare(options)

            WindowShellConfigStore(SplitLauncherConfigFile(options.configDirectory)).use { configStore ->
                val savedSize = configStore.loadWindowSettings()
                val initialBounds = WindowGeometry.centeredBounds(
                    width = savedSize.width,
                    height = savedSize.height,
                    workArea = WindowDisplay.primaryWorkArea(),
                )
                val runtime = LauncherRuntime(options, configStore)
                try {
                    runtime.start()
                    runWindowShell(initialBounds, configStore, runtime)
                } finally {
                    runtime.close()
                }
            }
        }
    } catch (cause: Exception) {
        System.err.println("Beacon Launcher failed to start: ${cause.message ?: cause::class.java.simpleName}")
        exitCode = 1
    }

    exitProcess(exitCode)
}

private fun configureComposeRendering() {
    if (System.getProperty(DIRECT3D_SYNCHRONOUS_LIVE_RESIZE_PROPERTY) == null) {
        System.setProperty(DIRECT3D_SYNCHRONOUS_LIVE_RESIZE_PROPERTY, "true")
    }
}

private fun runWindowShell(
    initialBounds: Rectangle,
    configStore: WindowShellConfigStore,
    runtime: LauncherRuntime,
) {
    application(exitProcessOnExit = false) {
        val lifecycle = remember(configStore) {
            WindowShellLifecycle(
                configStore = configStore,
                exitApplication = ::exitApplication,
            )
        }

        SwingWindow(
            create = {
                ComposeWindow().apply {
                    title = BeaconApplicationIdentity.NAME
                    defaultCloseOperation = WindowConstants.DO_NOTHING_ON_CLOSE
                    isUndecorated = true
                    isTransparent = false
                    background = AwtColor(BeaconColors.AppBackground.toArgb(), true)
                    isResizable = true
                    undecoratedResizerThickness = WindowMetrics.EDGE_RESIZE_REACH
                    minimumSize = Dimension(MIN_WINDOW_WIDTH, MIN_WINDOW_HEIGHT)
                    bounds = initialBounds
                    addNotify()
                    WindowsNativeWindowChrome.configureWindow(windowHandle)
                    lifecycle.attach(this)
                }
            },
            dispose = { window ->
                lifecycle.detach(window)
                window.dispose()
            },
        ) {
            BeaconTheme {
                BeaconApp(
                    window = window,
                    runtime = runtime,
                    onMinimize = { window.isMinimized = true },
                    onClose = lifecycle::requestClose,
                )
            }
        }
    }
}

private const val DIRECT3D_SYNCHRONOUS_LIVE_RESIZE_PROPERTY =
    "skiko.rendering.windows.direct3DSynchronousLiveResize"
