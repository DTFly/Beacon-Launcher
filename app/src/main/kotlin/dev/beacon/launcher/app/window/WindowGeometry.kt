package dev.beacon.launcher.app.window

import java.awt.Rectangle

internal object WindowGeometry {
    fun centeredBounds(width: Int, height: Int, workArea: Rectangle): Rectangle = Rectangle(
        workArea.x + (workArea.width - width) / 2,
        workArea.y + (workArea.height - height) / 2,
        width,
        height,
    )

}
