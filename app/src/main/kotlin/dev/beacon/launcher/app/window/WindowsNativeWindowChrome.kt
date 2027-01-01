package dev.beacon.launcher.app.window

import com.sun.jna.Library
import com.sun.jna.Native
import com.sun.jna.Pointer
import com.sun.jna.Structure
import com.sun.jna.ptr.IntByReference
import java.awt.Point
import java.awt.Rectangle

internal object WindowsNativeWindowChrome {
    private interface User32 : Library {
        fun GetWindowLongPtrW(window: Pointer, index: Int): Long
        fun SetWindowLongPtrW(window: Pointer, index: Int, newValue: Long): Long
        fun SetWindowPos(
            window: Pointer,
            insertAfter: Pointer?,
            x: Int,
            y: Int,
            width: Int,
            height: Int,
            flags: Int,
        ): Boolean
        fun GetWindowRect(window: Pointer, bounds: NativeRect): Boolean
        fun GetCursorPos(point: NativePoint): Boolean
    }

    private interface DwmApi : Library {
        fun DwmSetWindowAttribute(
            window: Pointer,
            attribute: Int,
            value: IntByReference,
            valueSize: Int,
        ): Int
    }

    @Structure.FieldOrder("left", "top", "right", "bottom")
    class NativeRect : Structure() {
        @JvmField var left: Int = 0
        @JvmField var top: Int = 0
        @JvmField var right: Int = 0
        @JvmField var bottom: Int = 0
    }

    @Structure.FieldOrder("x", "y")
    class NativePoint : Structure() {
        @JvmField var x: Int = 0
        @JvmField var y: Int = 0
    }

    private val user32 = Native.load("user32", User32::class.java)
    private val dwmApi by lazy {
        runCatching { Native.load("dwmapi", DwmApi::class.java) }.getOrNull()
    }

    fun windowBounds(hwnd: Long): Rectangle? {
        if (hwnd == 0L) return null
        val bounds = NativeRect()
        if (!user32.GetWindowRect(Pointer(hwnd), bounds)) return null
        return Rectangle(
            bounds.left,
            bounds.top,
            bounds.right - bounds.left,
            bounds.bottom - bounds.top,
        )
    }

    fun cursorPosition(): Point? {
        val point = NativePoint()
        if (!user32.GetCursorPos(point)) return null
        return Point(point.x, point.y)
    }

    fun setWindowBounds(hwnd: Long, bounds: Rectangle): Boolean {
        if (hwnd == 0L) return false
        return user32.SetWindowPos(
            Pointer(hwnd),
            null,
            bounds.x,
            bounds.y,
            bounds.width,
            bounds.height,
            SWP_NOZORDER or SWP_NOACTIVATE or SWP_NOOWNERZORDER or SWP_NOCOPYBITS,
        )
    }

    fun configureWindow(hwnd: Long) {
        if (hwnd == 0L) return
        val window = Pointer(hwnd)
        val style = user32.GetWindowLongPtrW(window, GWL_STYLE)
        if (style >= 0) {
            val adjustedStyle = style and WS_MAXIMIZEBOX.toLong().inv()
            if (adjustedStyle != style) {
                user32.SetWindowLongPtrW(window, GWL_STYLE, adjustedStyle)
                user32.SetWindowPos(
                    window,
                    null,
                    0,
                    0,
                    0,
                    0,
                    SWP_NOMOVE or SWP_NOSIZE or SWP_NOZORDER or SWP_NOACTIVATE or
                        SWP_FRAMECHANGED or SWP_NOCOPYBITS,
                )
            }
        }
        val cornerPreference = IntByReference(DWMWCP_ROUND)
        dwmApi?.DwmSetWindowAttribute(
            window,
            DWMWA_WINDOW_CORNER_PREFERENCE,
            cornerPreference,
            Int.SIZE_BYTES,
        )
    }

    private const val GWL_STYLE = -16
    private const val WS_MAXIMIZEBOX = 0x00010000
    private const val SWP_NOSIZE = 0x0001
    private const val SWP_NOMOVE = 0x0002
    private const val SWP_NOZORDER = 0x0004
    private const val SWP_NOACTIVATE = 0x0010
    private const val SWP_FRAMECHANGED = 0x0020
    private const val SWP_NOCOPYBITS = 0x0100
    private const val SWP_NOOWNERZORDER = 0x0200
    private const val DWMWA_WINDOW_CORNER_PREFERENCE = 33
    private const val DWMWCP_ROUND = 2
}
