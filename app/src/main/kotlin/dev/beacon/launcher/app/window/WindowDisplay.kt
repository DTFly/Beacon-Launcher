package dev.beacon.launcher.app.window

import java.awt.GraphicsEnvironment
import java.awt.Insets
import java.awt.Rectangle
import java.awt.Toolkit

internal object WindowDisplay {
    fun primaryWorkArea(): Rectangle {
        val configuration = GraphicsEnvironment.getLocalGraphicsEnvironment()
            .defaultScreenDevice
            .defaultConfiguration
        return workArea(
            bounds = configuration.bounds,
            insets = Toolkit.getDefaultToolkit().getScreenInsets(configuration),
        )
    }

    internal fun workArea(bounds: Rectangle, insets: Insets): Rectangle = Rectangle(
        bounds.x + insets.left,
        bounds.y + insets.top,
        bounds.width - insets.left - insets.right,
        bounds.height - insets.top - insets.bottom,
    )
}
