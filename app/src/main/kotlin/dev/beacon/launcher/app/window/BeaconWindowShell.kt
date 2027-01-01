package dev.beacon.launcher.app.window

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.hoverable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsHoveredAsState
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.awt.ComposeWindow
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.input.pointer.PointerIcon
import androidx.compose.ui.input.pointer.isPrimaryPressed
import androidx.compose.ui.input.pointer.pointerHoverIcon
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconShapes
import dev.beacon.launcher.app.ui.component.beaconClickableSurface
import java.awt.Cursor
import java.awt.Rectangle

@Composable
internal fun BeaconWindowShell(
    window: ComposeWindow,
    onMinimize: () -> Unit,
    onClose: () -> Unit,
    navigation: @Composable () -> Unit,
    content: @Composable () -> Unit,
) {
    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(BeaconColors.AppBackground),
    ) {
        Surface(
            modifier = Modifier
                .fillMaxSize()
                .clip(BeaconShapes.Rounded),
            shape = BeaconShapes.Rounded,
            color = BeaconColors.AppBackground,
            contentColor = BeaconColors.TextPrimary,
            tonalElevation = 0.dp,
            shadowElevation = 0.dp,
            border = BorderStroke(WindowMetrics.BORDER_THICKNESS, BeaconColors.Border),
        ) {
            Box(modifier = Modifier.fillMaxSize()) {
                Box(
                    modifier = Modifier
                        .fillMaxSize()
                        .padding(
                            top = WindowMetrics.TITLE_BAR_HEIGHT,
                            start = 8.dp,
                            end = 8.dp,
                            bottom = 24.dp,
                        ),
                ) {
                    content()
                }

                TitleBarMoveArea(window = window)
                WindowHeader(navigation = navigation)
                WindowControls(onMinimize = onMinimize, onClose = onClose)
            }
        }
    }
}

@Composable
private fun WindowHeader(navigation: @Composable () -> Unit) {
    Box(modifier = Modifier.fillMaxSize()) {
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .height(WindowMetrics.TITLE_BAR_HEIGHT)
                .padding(start = WindowMetrics.TITLE_TEXT_INSET),
            contentAlignment = Alignment.CenterStart,
        ) {
            Text(
                text = "Beacon Launcher",
                style = MaterialTheme.typography.titleSmall,
                color = BeaconColors.TextPrimary,
            )
        }
        Box(
            modifier = Modifier
                .align(Alignment.TopCenter)
                .height(WindowMetrics.TITLE_BAR_HEIGHT),
            contentAlignment = Alignment.Center,
        ) {
            navigation()
        }
        HorizontalDivider(
            modifier = Modifier
                .align(Alignment.TopStart)
                .offset(y = WindowMetrics.TITLE_BAR_HEIGHT)
                .fillMaxWidth(),
            thickness = WindowMetrics.DIVIDER_THICKNESS,
            color = BeaconColors.Border,
        )
    }
}

@Composable
private fun TitleBarMoveArea(window: ComposeWindow) {
    Box(
        modifier = Modifier
            .fillMaxWidth()
            .height(WindowMetrics.TITLE_BAR_HEIGHT)
            .pointerInput(window) {
                awaitEachGesture {
                    val down = awaitFirstDown()
                    if (!currentEvent.buttons.isPrimaryPressed) {
                        return@awaitEachGesture
                    }
                    val hwnd = window.windowHandle
                    val initialPointer = WindowsNativeWindowChrome.cursorPosition()
                        ?: return@awaitEachGesture
                    val initialBounds = WindowsNativeWindowChrome.windowBounds(hwnd)
                        ?: return@awaitEachGesture
                    var lastTarget = initialBounds
                    down.consume()

                    while (true) {
                        val event = awaitPointerEvent()
                        val change = event.changes.firstOrNull { it.id == down.id } ?: break
                        change.consume()
                        if (!change.pressed) break

                        val currentPointer = WindowsNativeWindowChrome.cursorPosition() ?: break
                        val target = Rectangle(
                            initialBounds.x + currentPointer.x - initialPointer.x,
                            initialBounds.y + currentPointer.y - initialPointer.y,
                            initialBounds.width,
                            initialBounds.height,
                        )
                        if (target != lastTarget) {
                            WindowsNativeWindowChrome.setWindowBounds(hwnd, target)
                            lastTarget = target
                        }
                    }
                }
            },
    )
}

@Composable
private fun BoxScope.WindowControls(
    onMinimize: () -> Unit,
    onClose: () -> Unit,
) {
    Row(
        modifier = Modifier
            .align(Alignment.TopEnd)
            .padding(
                top = (WindowMetrics.TITLE_BAR_HEIGHT - WindowMetrics.CONTROL_BUTTON_SIZE) / 2f,
                end = WindowMetrics.CONTROL_BUTTON_INSET,
            ),
        horizontalArrangement = Arrangement.spacedBy(WindowMetrics.CONTROL_BUTTON_GAP),
    ) {
        WindowControlButton(WindowControlKind.MINIMIZE, onMinimize)
        WindowControlButton(WindowControlKind.CLOSE, onClose)
    }
}

private enum class WindowControlKind {
    MINIMIZE,
    CLOSE,
}

@Composable
private fun WindowControlButton(kind: WindowControlKind, onClick: () -> Unit) {
    val interactionSource = remember { MutableInteractionSource() }
    val hovered by interactionSource.collectIsHoveredAsState()
    val pressed by interactionSource.collectIsPressedAsState()
    val active = hovered || pressed
    val glyph = when {
        kind == WindowControlKind.CLOSE && active -> BeaconColors.OnAccent
        active -> BeaconColors.TextPrimary
        else -> BeaconColors.TextSecondary
    }
    val description = if (kind == WindowControlKind.MINIMIZE) "最小化" else "关闭"

    Box(
        modifier = Modifier
            .size(WindowMetrics.CONTROL_BUTTON_SIZE)
            .beaconClickableSurface(
                interactionSource = interactionSource,
                normalColor = Color.Transparent,
                activeColor = if (kind == WindowControlKind.CLOSE) BeaconColors.CloseHover else BeaconColors.ControlHover,
                onClick = onClick,
            )
            .semantics { contentDescription = description }
            .pointerHoverIcon(PointerIcon(Cursor(Cursor.HAND_CURSOR))),
        contentAlignment = Alignment.Center,
    ) {
        Canvas(modifier = Modifier.size(WindowMetrics.CONTROL_GLYPH_SIZE)) {
            val strokeWidth = WindowMetrics.CONTROL_GLYPH_STROKE.toPx()
            when (kind) {
                WindowControlKind.MINIMIZE -> {
                    val y = size.height / 2f
                    drawLine(glyph, Offset(size.width * 0.18f, y), Offset(size.width * 0.82f, y), strokeWidth, cap = StrokeCap.Round)
                }

                WindowControlKind.CLOSE -> {
                    val inset = size.minDimension * 0.18f
                    drawLine(glyph, Offset(inset, inset), Offset(size.width - inset, size.height - inset), strokeWidth, cap = StrokeCap.Round)
                    drawLine(glyph, Offset(size.width - inset, inset), Offset(inset, size.height - inset), strokeWidth, cap = StrokeCap.Round)
                }
            }
        }
    }
}
