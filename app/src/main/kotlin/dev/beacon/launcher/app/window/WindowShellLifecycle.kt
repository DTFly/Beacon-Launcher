package dev.beacon.launcher.app.window

import androidx.compose.ui.awt.ComposeWindow
import java.awt.event.ComponentAdapter
import java.awt.event.ComponentEvent
import java.awt.event.WindowAdapter
import java.awt.event.WindowEvent
import java.util.concurrent.atomic.AtomicBoolean
import javax.swing.Timer

internal class WindowShellLifecycle(
    private val configStore: WindowShellConfigStore,
    private val exitApplication: () -> Unit,
    private val saveDelayMillis: Int = RESIZE_SAVE_DELAY_MILLIS,
) {
    private val closing = AtomicBoolean(false)
    private var trackedWindow: ComposeWindow? = null
    private var windowHasOpened = false

    private val saveTimer = Timer(saveDelayMillis) {
        saveSizeAsync()
    }.apply {
        isRepeats = false
    }

    private val windowListener = object : WindowAdapter() {
        override fun windowOpened(event: WindowEvent) {
            val window = trackedWindow ?: return
            if (event.window !== window) return
            windowHasOpened = true
            WindowsNativeWindowChrome.configureWindow(window.windowHandle)
        }

        override fun windowClosing(event: WindowEvent) {
            if (event.window === trackedWindow) {
                requestClose()
            }
        }
    }

    private val componentListener = object : ComponentAdapter() {
        override fun componentResized(event: ComponentEvent) {
            if (windowHasOpened && !closing.get()) {
                saveTimer.restart()
            }
        }
    }

    fun attach(window: ComposeWindow) {
        trackedWindow = window
        window.addWindowListener(windowListener)
        window.addComponentListener(componentListener)
    }

    fun requestClose() {
        val window = trackedWindow ?: return
        if (!closing.compareAndSet(false, true)) return

        saveTimer.stop()
        configStore.saveWindowSizeBlocking(window.width, window.height)
        exitApplication()
    }

    fun detach(window: ComposeWindow) {
        saveTimer.stop()
        window.removeWindowListener(windowListener)
        window.removeComponentListener(componentListener)
        if (trackedWindow === window) {
            trackedWindow = null
        }
    }

    private fun saveSizeAsync() {
        val window = trackedWindow ?: return
        if (closing.get() || !window.isDisplayable) return
        configStore.saveWindowSizeAsync(window.width, window.height)
    }

    private companion object {
        const val RESIZE_SAVE_DELAY_MILLIS = 300
    }
}
