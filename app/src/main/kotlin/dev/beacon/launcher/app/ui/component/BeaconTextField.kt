package dev.beacon.launcher.app.ui.component

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsFocusedAsState
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.LocalTextStyle
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconMetrics
import dev.beacon.launcher.app.ui.design.BeaconShapes

@Composable
internal fun BeaconTextField(
    value: String,
    onValueChange: (String) -> Unit,
    label: @Composable () -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    readOnly: Boolean = false,
    isError: Boolean = false,
    visualTransformation: VisualTransformation = VisualTransformation.None,
    interactionSource: MutableInteractionSource? = null,
) {
    val resolvedInteractionSource = interactionSource ?: remember { MutableInteractionSource() }
    val focused by resolvedInteractionSource.collectIsFocusedAsState()
    val shape = BeaconShapes.Rounded
    val borderColor = when {
        isError -> BeaconColors.CloseHover
        focused -> BeaconColors.Accent
        !enabled -> BeaconColors.Border.copy(alpha = 0.48f)
        else -> BeaconColors.Border
    }
    val contentColor = when {
        !enabled -> BeaconColors.TextSecondary.copy(alpha = 0.64f)
        isError -> BeaconColors.CloseHover
        else -> BeaconColors.TextPrimary
    }
    val labelColor = when {
        isError -> BeaconColors.CloseHover
        focused -> BeaconColors.Accent
        !enabled -> BeaconColors.TextSecondary.copy(alpha = 0.64f)
        else -> BeaconColors.TextSecondary
    }

    BasicTextField(
        value = value,
        onValueChange = onValueChange,
        modifier = modifier.height(BeaconMetrics.InputHeight),
        enabled = enabled,
        readOnly = readOnly,
        textStyle = MaterialTheme.typography.bodyMedium.copy(color = contentColor),
        cursorBrush = SolidColor(BeaconColors.Accent),
        visualTransformation = visualTransformation,
        singleLine = true,
        maxLines = 1,
        interactionSource = resolvedInteractionSource,
        decorationBox = { innerTextField ->
            Box(
                modifier = Modifier
                    .fillMaxSize()
                    .background(BeaconColors.CardSurface, shape)
                    .border(1.dp, borderColor, shape),
            ) {
                CompositionLocalProvider(
                    LocalContentColor provides labelColor,
                    LocalTextStyle provides MaterialTheme.typography.labelSmall,
                ) {
                    Box(
                        modifier = Modifier
                            .align(Alignment.TopStart)
                            .padding(start = 12.dp, top = 2.dp, end = 12.dp),
                    ) {
                        label()
                    }
                }
                Box(
                    modifier = Modifier
                        .fillMaxSize()
                        .padding(start = 12.dp, top = 18.dp, end = 12.dp, bottom = 2.dp),
                    contentAlignment = Alignment.CenterStart,
                ) {
                    innerTextField()
                }
            }
        },
    )
}
