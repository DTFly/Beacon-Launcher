package dev.beacon.launcher.app.window

import java.awt.Insets
import java.awt.Rectangle
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class WindowGeometryTest {
    @Test
    fun `centers a window inside an offset work area`() {
        val workArea = Rectangle(100, 50, 1_001, 701)

        assertEquals(
            Rectangle(200, 100, 800, 600),
            WindowGeometry.centeredBounds(width = 800, height = 600, workArea = workArea),
        )
    }

    @Test
    fun `keeps oversized window bounds centered on the work area`() {
        val centered = WindowGeometry.centeredBounds(
            width = 1_200,
            height = 800,
            workArea = Rectangle(0, 0, 1_000, 700),
        )

        assertEquals(Rectangle(-100, -50, 1_200, 800), centered)
    }

    @Test
    fun `uses AWT bounds without scaling them a second time`() {
        val workArea = WindowDisplay.workArea(
            bounds = Rectangle(0, 0, 1_707, 1_067),
            insets = Insets(0, 0, 48, 0),
        )

        assertEquals(Rectangle(0, 0, 1_707, 1_019), workArea)
    }

}
